using System;
using System.Collections.Generic;
using System.Linq;
using SignageUnicorn.Api.Models;

namespace SignageUnicorn.Api.Services.Media
{
    /// <summary>
    /// Rules for the kiosk's idle "safety jingle" (system setting <c>safety_jingle_id</c>).
    ///
    /// Incident 27-11-2026 (BUG-JINGLE-01): the admin had chosen a VIDEO as the jingle. Every kiosk up to
    /// client 2.8.8 shows the jingle in an &lt;img&gt;, so hundreds of idle screens painted a black panel
    /// with the alt text "Safety Jingle". Client 2.8.9 renders by media type; this class makes the server
    /// side safe for every client (API 2.8.16, BUG-JINGLE-02):
    ///  - the device GET answers only what the caller can show: a legacy caller (no <c>accept</c>) gets an
    ///    image id or nothing; a client that says <c>accept=image,video</c> gets either kind;
    ///  - a jingle that is missing, deleted, expired or quarantined by the integrity checker is withheld
    ///    (the kiosk then shows its bundled picture instead of a broken one);
    ///  - the admin POST refuses anything that is not an existing image or video.
    /// </summary>
    public static class IdleJingleRules
    {
        public const string SettingKey = "safety_jingle_id";
        public const string KindImage = "image";
        public const string KindVideo = "video";
        public const string KindAudio = "audio";
        public const string KindUnknown = "unknown";

        /// <summary>First kiosk client that can show a video jingle (BUG-JINGLE-01 fix).</summary>
        public const string FirstVideoCapableClient = "2.8.9";

        public const string ReasonOk = "ok";
        public const string ReasonUnset = "unset";
        public const string ReasonMissing = "missing";
        public const string ReasonInactive = "inactive";
        public const string ReasonExpired = "expired";
        public const string ReasonQuarantined = "quarantined";
        public const string ReasonUnsupported = "unsupported";
        public const string ReasonNotAccepted = "not-accepted";

        public static bool IsJingleKey(string? key) => string.Equals(key?.Trim(), SettingKey, StringComparison.OrdinalIgnoreCase);

        /// <summary>image | video | audio | unknown, from the file name first, then the blob url (query string ignored).</summary>
        public static string KindOf(string? fileName, string? blobUrl)
        {
            foreach (var name in new[] { fileName, blobUrl })
            {
                var ext = ExtensionOf(name);
                if (ext == null) continue;
                if (MediaFileValidator.IsImageExtension(ext)) return KindImage;
                if (MediaFileValidator.IsVideoExtension(ext)) return KindVideo;
                if (MediaFileValidator.IsAudioExtension(ext)) return KindAudio;
            }
            return KindUnknown;
        }

        private static string? ExtensionOf(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var s = name.Trim();
            var q = s.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) s = s.Substring(0, q);
            var slash = s.LastIndexOfAny(new[] { '/', '\\' });
            if (slash >= 0) s = s.Substring(slash + 1);
            var dot = s.LastIndexOf('.');
            if (dot < 0 || dot == s.Length - 1) return null;
            return s.Substring(dot);
        }

        /// <summary>
        /// Kinds the caller can show. No <c>accept</c> (every client up to 2.8.8, the old web player) means
        /// images only; otherwise the listed kinds, restricted to image/video; nothing recognisable falls
        /// back to images only.
        /// </summary>
        public static HashSet<string> ParseAccept(string? accept)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(accept))
            {
                foreach (var part in accept.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var k = part.Trim().ToLowerInvariant();
                    if (k == KindImage || k == KindVideo) set.Add(k);
                }
            }
            if (set.Count == 0) set.Add(KindImage);
            return set;
        }

        /// <summary>
        /// The id a caller may use as its idle jingle, or "" when it must keep its bundled picture.
        /// <paramref name="reason"/> explains "" (unset, missing, inactive, expired, quarantined,
        /// unsupported, not-accepted) and is "ok" otherwise.
        /// </summary>
        public static string Resolve(string? settingValue, MediaFile? media, bool quarantined, ISet<string> accept, DateTime utcNow, out string reason)
        {
            var id = settingValue?.Trim() ?? string.Empty;
            if (id.Length == 0) { reason = ReasonUnset; return string.Empty; }
            var problem = Problem(media, quarantined, utcNow);
            if (problem != null) { reason = problem; return string.Empty; }
            var kind = KindOf(media!.FileName, media.BlobUrl);
            if (kind != KindImage && kind != KindVideo) { reason = ReasonUnsupported; return string.Empty; }
            if (!accept.Contains(kind)) { reason = ReasonNotAccepted; return string.Empty; }
            reason = ReasonOk;
            return id;
        }

        /// <summary>null when the media exists, is active, not expired and not quarantined; otherwise the reason.</summary>
        public static string? Problem(MediaFile? media, bool quarantined, DateTime utcNow)
        {
            if (media == null) return ReasonMissing;
            if (string.Equals(media.Active, "N", StringComparison.OrdinalIgnoreCase)) return ReasonInactive;
            if (media.EndDate.HasValue && media.EndDate.Value <= utcNow) return ReasonExpired;
            if (quarantined) return ReasonQuarantined;
            return null;
        }

        /// <summary>Admin POST: null when the selection is acceptable, otherwise the message for the 400.</summary>
        public static string? ValidateSelection(MediaFile? media, bool quarantined, DateTime utcNow)
        {
            var problem = Problem(media, quarantined, utcNow);
            switch (problem)
            {
                case ReasonMissing: return "Safety jingle: media not found.";
                case ReasonInactive: return "Safety jingle: that media is deleted or inactive.";
                case ReasonExpired: return "Safety jingle: that media has expired (end date passed).";
                case ReasonQuarantined: return "Safety jingle: that media is held back by the integrity checker (hash mismatch); fix it first.";
            }
            var kind = KindOf(media!.FileName, media.BlobUrl);
            if (kind == KindImage || kind == KindVideo) return null;
            return kind == KindAudio
                ? "Safety jingle must be an image or a video; an audio file cannot be shown on an idle screen."
                : "Safety jingle must be an image or a video (unrecognised file type).";
        }

        /// <summary>
        /// True when a device on this client version still shows the jingle in an &lt;img&gt; (below 2.8.9).
        /// Accepts "Client 2.8.8", "2.8.8", "v2.8.8". Unknown or unparseable versions count as legacy.
        /// </summary>
        public static bool IsBelowVideoCapable(string? appVersion)
        {
            var v = ParseVersion(appVersion);
            if (v == null) return true;
            return v < ParseVersion(FirstVideoCapableClient);
        }

        public static Version? ParseVersion(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var digits = new string(text.SkipWhile(c => !char.IsDigit(c)).TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
            if (digits.Length == 0) return null;
            var parts = digits.Split('.');
            if (parts.Length == 1) digits += ".0";
            return Version.TryParse(digits, out var v) ? v : null;
        }
    }
}
