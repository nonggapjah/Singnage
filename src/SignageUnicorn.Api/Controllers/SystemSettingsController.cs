using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using SignageUnicorn.Api.Constants;
using SignageUnicorn.Api.Models;
using SignageUnicorn.Api.Models.Responses;
using SignageUnicorn.Api.Repositories.Interfaces;
using SignageUnicorn.Api.Services.Media;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SignageUnicorn.Api.Controllers
{
    [ApiController]
    [Route("api/v1/system/settings")]
    [Authorize(Roles = UserRoles.Admin)]
    public class SystemSettingsController : ControllerBase
    {
        private readonly ISystemSettingsRepository _repository;
        private readonly IWebHostEnvironment _env;
        private readonly IMediaRepository _media;
        private readonly IDeviceRepository _devices;
        private readonly MediaIntegrityState _integrity;

        public SystemSettingsController(ISystemSettingsRepository repository, IWebHostEnvironment env,
                                        IMediaRepository media, IDeviceRepository devices, MediaIntegrityState integrity)
        {
            _repository = repository;
            _env = env;
            _media = media;
            _devices = devices;
            _integrity = integrity;
        }

        /// <summary>
        /// Devices read settings here without a session. For <c>safety_jingle_id</c> (BUG-JINGLE-02, API
        /// 2.8.16) the answer is filtered to what the caller can show: <c>?accept=image,video</c> (client
        /// 2.8.9+) may get a video, a caller without <c>accept</c> (every client up to 2.8.8) only an image.
        /// A jingle that is missing, deleted, expired or quarantined is withheld ("" = keep the bundled
        /// picture). Errors propagate as 5xx on purpose: a kiosk keeps its cached jingle on a failed call
        /// and drops it only on an explicit "".
        /// </summary>
        [HttpGet("{key}")]
        [AllowAnonymous]
        public async Task<IActionResult> Get(string key, [FromQuery] string? accept = null)
        {
            var value = await _repository.GetSettingAsync(key);
            if (IdleJingleRules.IsJingleKey(key))
            {
                var r = await ResolveJingleAsync(value, accept);
                return Ok(ApiResponse<string>.SuccessResponse(r.Id));
            }
            return Ok(ApiResponse<string>.SuccessResponse(value));
        }

        /// <summary>Admin view of the idle jingle: what is configured, whether screens can show it, and how many
        /// online screens still run a client that shows the jingle in an &lt;img&gt; (below 2.8.9).</summary>
        [HttpGet("safety-jingle/status")]
        public async Task<IActionResult> SafetyJingleStatus()
        {
            var value = await _repository.GetSettingAsync(IdleJingleRules.SettingKey);
            var r = await ResolveJingleAsync(value, "image,video");
            var screens = (await _devices.GetAllDevicesAsync())
                .Where(d => !string.Equals(d.PlaybackMode, "audio", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var online = screens.Where(d => string.Equals(d.Status, "ONLINE", StringComparison.OrdinalIgnoreCase)).ToList();
            var legacyOnline = online.Count(d => IdleJingleRules.IsBelowVideoCapable(d.AppVersion));
            var legacyTotal = screens.Count(d => IdleJingleRules.IsBelowVideoCapable(d.AppVersion));
            return Ok(ApiResponse<object>.SuccessResponse(new
            {
                mediaId = string.IsNullOrWhiteSpace(value) ? null : value.Trim(),
                displayName = r.Media?.DisplayName ?? r.Media?.FileName,
                fileName = r.Media?.FileName,
                kind = r.Kind,
                status = r.Reason,
                screensOnline = online.Count,
                legacyScreensOnline = legacyOnline,
                legacyScreensTotal = legacyTotal,
                firstVideoCapableClient = IdleJingleRules.FirstVideoCapableClient,
                // A video jingle is withheld from legacy screens: they show their bundled picture when idle.
                legacyScreensGetBundledPicture = r.Reason == IdleJingleRules.ReasonOk && r.Kind == IdleJingleRules.KindVideo
            }));
        }

        [HttpGet("setup/download")]
        [AllowAnonymous]
        public async Task<IActionResult> DownloadSetup()
        {
            var path = Path.Combine(_env.ContentRootPath, "wwwroot", "setup", "Signage_Unicorn_Setup_latest.exe");
            if (!System.IO.File.Exists(path)) return NotFound(ApiResponse<string>.ErrorResponse(404, "Setup file not found"));

            // The download name used to be hard-coded to 2.5.9 while the file behind it kept being
            // replaced -- by 01-09-2026 it was handing out 2.7.4 under the 2.5.9 name. Take the
            // version from the same setting the players read, so the name cannot drift again.
            var version = await _repository.GetSettingAsync("LatestClientVersion");
            var downloadName = string.IsNullOrWhiteSpace(version)
                ? "Signage_Unicorn_Setup.exe"
                : $"Signage_Unicorn_Setup_{version}.exe";

            // Streamed, not ReadAllBytesAsync: the installer is ~70 MB and buffering a copy per
            // request put that much on the heap for every screen downloading at once. Range
            // processing also lets an interrupted download resume instead of restarting.
            return PhysicalFile(path, "application/vnd.microsoft.portable-executable", downloadName, enableRangeProcessing: true);
        }

        [HttpPost]
        public async Task<IActionResult> Set([FromBody] SettingRequest request)
        {
            if (string.IsNullOrEmpty(request.Key)) return BadRequest(ApiResponse<bool>.ErrorResponse(400, "Key is required"));

            if (IdleJingleRules.IsJingleKey(request.Key))
            {
                // BUG-JINGLE-02: only an existing, active, not-quarantined image or video may become the
                // jingle. (An empty value clears it; the kiosks then show their bundled picture.)
                var id = request.Value?.Trim() ?? string.Empty;
                if (id.Length > 0)
                {
                    var media = await _media.GetByIdAsync(id);
                    var error = IdleJingleRules.ValidateSelection(media, IsQuarantined(id, media), DateTime.UtcNow);
                    if (error != null) return BadRequest(ApiResponse<bool>.ErrorResponse(400, error));
                }
                await _repository.SetSettingAsync(IdleJingleRules.SettingKey, id);
                return Ok(ApiResponse<bool>.SuccessResponse(true, "Setting saved"));
            }

            await _repository.SetSettingAsync(request.Key, request.Value);
            return Ok(ApiResponse<bool>.SuccessResponse(true, "Setting saved"));
        }

        private sealed record JingleResolution(string Id, string Reason, MediaFile? Media, string? Kind);

        private async Task<JingleResolution> ResolveJingleAsync(string? settingValue, string? accept)
        {
            var id = settingValue?.Trim() ?? string.Empty;
            MediaFile? media = null;
            var quarantined = false;
            if (id.Length > 0)
            {
                media = await _media.GetByIdAsync(id);
                quarantined = IsQuarantined(id, media);
            }
            var resolved = IdleJingleRules.Resolve(id, media, quarantined, IdleJingleRules.ParseAccept(accept), DateTime.UtcNow, out var reason);
            return new JingleResolution(resolved, reason, media, media == null ? null : IdleJingleRules.KindOf(media.FileName, media.BlobUrl));
        }

        // The quarantine set is keyed by numeric id AND uuid; the setting may hold either form.
        private bool IsQuarantined(string id, MediaFile? media)
            => _integrity.IsQuarantined(id, media?.BlobUrl)
               || (media != null && !string.IsNullOrEmpty(media.MediaId) && _integrity.IsQuarantined(media.MediaId, media.BlobUrl));
    }

    public class SettingRequest
    {
        public string Key { get; set; }
        public string Value { get; set; }
    }
}
