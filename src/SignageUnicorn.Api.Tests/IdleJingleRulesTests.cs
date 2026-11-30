using System;
using SignageUnicorn.Api.Models;
using SignageUnicorn.Api.Services.Media;
using Xunit;

namespace SignageUnicorn.Api.Tests
{
    // BUG-JINGLE-02 (API 2.8.16): the server never hands a kiosk an idle jingle it cannot show.
    public class IdleJingleRulesTests
    {
        private static readonly DateTime Now = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);
        private static MediaFile Media(string fileName, string? blobUrl = null, string active = "Y", DateTime? end = null)
            => new MediaFile { MediaId = "14", FileName = fileName, BlobUrl = blobUrl ?? ("/media/" + fileName), Active = active, EndDate = end };

        [Theory]
        [InlineData("VDO Visual Villa.mp4", null, "video")]
        [InlineData("poster.PNG", null, "image")]
        [InlineData("no-extension", "/media/183feb57_v2.webm?x=1", "video")]
        [InlineData("jingle.mp3", null, "audio")]
        [InlineData("file", "/media/file", "unknown")]
        [InlineData(null, null, "unknown")]
        public void KindComesFromTheFileNameThenTheBlobUrl(string? fileName, string? blobUrl, string kind)
            => Assert.Equal(kind, IdleJingleRules.KindOf(fileName, blobUrl));

        [Fact]
        public void LegacyCallerWithoutAcceptGetsImagesOnly()
        {
            var accept = IdleJingleRules.ParseAccept(null);
            Assert.Equal("", IdleJingleRules.Resolve("14", Media("VDO Visual Villa.mp4"), false, accept, Now, out var reason));
            Assert.Equal(IdleJingleRules.ReasonNotAccepted, reason);
            Assert.Equal("14", IdleJingleRules.Resolve("14", Media("poster.jpg"), false, accept, Now, out reason));
            Assert.Equal(IdleJingleRules.ReasonOk, reason);
        }

        [Fact]
        public void VideoCapableCallerGetsTheVideo()
        {
            var accept = IdleJingleRules.ParseAccept("image,video");
            Assert.Equal("14", IdleJingleRules.Resolve("14", Media("VDO Visual Villa.mp4"), false, accept, Now, out var reason));
            Assert.Equal(IdleJingleRules.ReasonOk, reason);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("audio")]
        [InlineData("garbage;;")]
        public void UnusableAcceptFallsBackToImagesOnly(string accept)
        {
            var set = IdleJingleRules.ParseAccept(accept);
            Assert.Single(set);
            Assert.Contains("image", set);
        }

        [Fact]
        public void WithheldWhenMissingInactiveExpiredQuarantinedOrAudio()
        {
            var both = IdleJingleRules.ParseAccept("image,video");
            Assert.Equal("", IdleJingleRules.Resolve("", Media("a.jpg"), false, both, Now, out var r)); Assert.Equal(IdleJingleRules.ReasonUnset, r);
            Assert.Equal("", IdleJingleRules.Resolve("14", null, false, both, Now, out r)); Assert.Equal(IdleJingleRules.ReasonMissing, r);
            Assert.Equal("", IdleJingleRules.Resolve("14", Media("a.jpg", active: "N"), false, both, Now, out r)); Assert.Equal(IdleJingleRules.ReasonInactive, r);
            Assert.Equal("", IdleJingleRules.Resolve("14", Media("a.jpg", end: Now.AddMinutes(-1)), false, both, Now, out r)); Assert.Equal(IdleJingleRules.ReasonExpired, r);
            Assert.Equal("14", IdleJingleRules.Resolve("14", Media("a.jpg", end: Now.AddMinutes(1)), false, both, Now, out r)); Assert.Equal(IdleJingleRules.ReasonOk, r);
            Assert.Equal("", IdleJingleRules.Resolve("14", Media("a.jpg"), true, both, Now, out r)); Assert.Equal(IdleJingleRules.ReasonQuarantined, r);
            Assert.Equal("", IdleJingleRules.Resolve("14", Media("spot.mp3"), false, both, Now, out r)); Assert.Equal(IdleJingleRules.ReasonUnsupported, r);
        }

        [Fact]
        public void AdminSelectionIsValidatedWithAMessagePerCause()
        {
            Assert.Null(IdleJingleRules.ValidateSelection(Media("a.jpg"), false, Now));
            Assert.Null(IdleJingleRules.ValidateSelection(Media("a.mp4"), false, Now));
            Assert.Contains("not found", IdleJingleRules.ValidateSelection(null, false, Now));
            Assert.Contains("deleted", IdleJingleRules.ValidateSelection(Media("a.jpg", active: "n"), false, Now));
            Assert.Contains("expired", IdleJingleRules.ValidateSelection(Media("a.jpg", end: Now), false, Now));
            Assert.Contains("integrity", IdleJingleRules.ValidateSelection(Media("a.jpg"), true, Now));
            Assert.Contains("audio", IdleJingleRules.ValidateSelection(Media("a.mp3"), false, Now));
            Assert.Contains("unrecognised", IdleJingleRules.ValidateSelection(Media("a", "/media/a"), false, Now));
        }

        [Theory]
        [InlineData("Client 2.8.8", true)]
        [InlineData("2.8.8", true)]
        [InlineData("v2.8.0", true)]
        [InlineData("Client 2.8.9", false)]
        [InlineData("2.8.10", false)]
        [InlineData("2.9.0", false)]
        [InlineData("3.0", false)]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("unknown", true)]
        public void ClientsBelow289StillShowTheJingleInAnImg(string? appVersion, bool legacy)
            => Assert.Equal(legacy, IdleJingleRules.IsBelowVideoCapable(appVersion));

        [Fact]
        public void JingleKeyMatchIsCaseInsensitiveAndTrimmed()
        {
            Assert.True(IdleJingleRules.IsJingleKey(" Safety_Jingle_ID "));
            Assert.False(IdleJingleRules.IsJingleKey("LatestClientVersion"));
            Assert.False(IdleJingleRules.IsJingleKey(null));
        }
    }
}
