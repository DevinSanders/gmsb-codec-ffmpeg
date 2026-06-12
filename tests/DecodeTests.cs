using System;
using System.IO;
using FluentAssertions;
using NAudio.Wave;
using Xunit;

namespace FfmpegCodecPlugin.Tests;

/// <summary>
/// End-to-end decode of a committed fixture. These require FFmpeg's native
/// shared libraries; when the probe failed (<see cref="FfmpegProbeFixture.Available"/>
/// is false) each test skips rather than fails.
/// </summary>
public sealed class DecodeTests : IClassFixture<FfmpegProbeFixture>
{
    private readonly FfmpegProbeFixture _fx;

    public DecodeTests(FfmpegProbeFixture fx) => _fx = fx;

    private static string FixturePath =>
        Path.Combine(AppContext.BaseDirectory, "fixtures", "tiny.mp3");

    private void SkipIfUnavailable()
    {
        if (!_fx.Available)
            Assert.Skip("FFmpeg shared libraries not available on this runner.");
        File.Exists(FixturePath).Should().BeTrue($"fixture should be copied to output at {FixturePath}");
    }

    [Fact]
    public void CreateStream_DecodesToHostMixerFormat()
    {
        SkipIfUnavailable();

        using var ws = _fx.Plugin.CreateStream(FixturePath);

        ws.WaveFormat.Encoding.Should().Be(WaveFormatEncoding.IeeeFloat);
        ws.WaveFormat.SampleRate.Should().Be(48_000);
        ws.WaveFormat.Channels.Should().Be(2);
        ws.CanSeek.Should().BeTrue("a local file is seekable");

        // Length is derived from the container duration (~0.4 s). Allow a wide
        // band — just confirm it's in the right ballpark, not zero or absurd.
        long expected = (long)(0.4 * ws.WaveFormat.AverageBytesPerSecond);
        ws.Length.Should().BeInRange(expected / 2, expected * 2);
    }

    [Fact]
    public void Read_ReturnsDecodedAudio()
    {
        SkipIfUnavailable();

        using var ws = _fx.Plugin.CreateStream(FixturePath);

        var buffer = new byte[ws.WaveFormat.AverageBytesPerSecond]; // ~1 s
        int total = 0;
        int read;
        while ((read = ws.Read(buffer, 0, buffer.Length)) > 0)
            total += read;

        total.Should().BeGreaterThan(0, "the fixture contains audio");
        // Output is whole interleaved float frames.
        (total % (ws.WaveFormat.Channels * sizeof(float))).Should().Be(0);
    }

    [Fact]
    public void Position_RoundTrips()
    {
        SkipIfUnavailable();

        using var ws = _fx.Plugin.CreateStream(FixturePath);

        // Quarter-second offset, aligned to a frame boundary.
        int frame = ws.WaveFormat.Channels * sizeof(float);
        long target = (ws.WaveFormat.AverageBytesPerSecond / 4) / frame * frame;

        ws.Position = target;
        ws.Position.Should().Be(target);

        // And we can still pull samples after seeking.
        var buffer = new byte[frame * 256];
        ws.Read(buffer, 0, buffer.Length).Should().BeGreaterThan(0);
    }

    [Fact]
    public void Position_ClampsNegativeToZero()
    {
        SkipIfUnavailable();

        using var ws = _fx.Plugin.CreateStream(FixturePath);
        ws.Position = -1000;
        ws.Position.Should().Be(0);
    }
}
