using System;
using System.Linq;
using FluentAssertions;
using Xunit;

using PluginUnderTest = global::FfmpegCodecPlugin.FfmpegCodecPlugin;

namespace FfmpegCodecPlugin.Tests;

/// <summary>
/// Declaration + dormant-state tests. The identity and dormant cases need no
/// FFmpeg; the pattern / content-type cases only assert their full contents
/// when the probe succeeded (otherwise the lists are intentionally empty).
/// </summary>
public sealed class DeclarationTests : IClassFixture<FfmpegProbeFixture>
{
    private readonly FfmpegProbeFixture _fx;

    public DeclarationTests(FfmpegProbeFixture fx) => _fx = fx;

    // ---- Identity (FFmpeg-independent) -------------------------------------

    [Fact]
    public void Identity_IsStable()
    {
        _fx.Plugin.Id.Should().Be("codec.ffmpeg");
        _fx.Plugin.Name.Should().Be("FFmpeg Codec");
        _fx.Plugin.Author.Should().Be("Devin Sanders");
        _fx.Plugin.Description.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Version_IsAParseableSemverPrefix()
    {
        // PluginVersion.OfAssembly reads AssemblyInformationalVersion; for a
        // local build that's the csproj <Version>. We don't pin the exact
        // value (a tagged release overrides it) — just that it's a sane,
        // dotted numeric version, never empty.
        var version = _fx.Plugin.Version;
        version.Should().NotBeNullOrWhiteSpace();
        Version.TryParse(version.Split('-')[0], out _).Should().BeTrue(
            "the leading (pre-release-stripped) portion should parse as a Version");
    }

    [Fact]
    public void SupportsStreamInput_IsFalse()
        // No AVIO custom-IO yet — must stay false so codec.webstream skips us.
        => _fx.Plugin.SupportsStreamInput.Should().BeFalse();

    // ---- Dormant state (deterministic, no FFmpeg needed) -------------------

    [Fact]
    public void BeforeInitialize_IsDormant()
    {
        // A fresh, un-initialized plugin has _ffmpegAvailable == false
        // regardless of what's installed, so this is environment-independent.
        var dormant = new PluginUnderTest();

        dormant.SupportedPatterns.Should().BeEmpty();
        dormant.SupportedContentTypes.Should().BeEmpty();

        var act = () => dormant.CreateStream("anything.mp3");
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*FFmpeg was not detected*");
    }

    // ---- Pattern / content-type catalog (only when probe succeeded) --------

    [Fact]
    public void SupportedPatterns_AdvertiseExpectedExtensions_WhenAvailable()
    {
        if (!_fx.Available)
            Assert.Skip("FFmpeg shared libraries not available on this runner.");

        _fx.Plugin.SupportedPatterns.Should().Contain(new[]
        {
            ".mp3", ".ogg", ".oga", ".flac", ".opus",
            ".aac", ".m4a", ".m4b", ".mp4", ".wma",
            ".aiff", ".aif", ".ac3", ".amr", ".mka", ".webm", ".alac",
        });

        // .wav is deliberately left to the host's built-in WaveFileReader.
        _fx.Plugin.SupportedPatterns.Should().NotContain(".wav");

        // Every pattern is a normalized lower-case extension with a leading dot.
        _fx.Plugin.SupportedPatterns.Should().OnlyContain(
            p => p.StartsWith('.') && p == p.ToLowerInvariant());
    }

    [Fact]
    public void SupportedContentTypes_AdvertiseExpectedMimes_WhenAvailable()
    {
        if (!_fx.Available)
            Assert.Skip("FFmpeg shared libraries not available on this runner.");

        _fx.Plugin.SupportedContentTypes.Should().Contain(new[]
        {
            "audio/mpeg", "audio/ogg", "audio/flac", "audio/opus",
            "audio/aac", "audio/mp4", "audio/x-ms-wma",
            "audio/ac3", "audio/eac3",
            "audio/amr", "audio/3gpp",
            "audio/matroska", "audio/x-matroska", "audio/webm",
        });
    }
}
