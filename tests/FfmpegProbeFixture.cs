using System;
using System.IO;
using System.Linq;

// The plugin's type and its namespace are both "FfmpegCodecPlugin"; alias the
// type (via global:: so it resolves unambiguously) to keep references clean.
using PluginUnderTest = global::FfmpegCodecPlugin.FfmpegCodecPlugin;

namespace FfmpegCodecPlugin.Tests;

/// <summary>
/// Shared fixture: constructs a single <see cref="PluginUnderTest"/>, runs its
/// real <c>Initialize</c> probe once, and reports whether FFmpeg's native
/// shared libraries were found on this machine.
///
/// <para>The decode / seek tests can only run when FFmpeg is actually present
/// (the gyan "essentials" static build ships <c>ffmpeg.exe</c> but no shared
/// <c>av*.dll</c>, so a box can have the CLI yet still probe as unavailable).
/// Tests consult <see cref="Available"/> and call <c>Assert.Skip</c> when it's
/// false rather than failing — mirroring CLAUDE.md's note that these cases are
/// no-ops on a runner without the libs.</para>
/// </summary>
public sealed class FfmpegProbeFixture : IDisposable
{
    private readonly string _dataPath;

    public PluginUnderTest Plugin { get; }

    /// <summary>True when the probe in <c>Initialize</c> bound the native libs
    /// (i.e. <c>SupportedPatterns</c> came back non-empty).</summary>
    public bool Available { get; }

    public FfmpegProbeFixture()
    {
        _dataPath = Path.Combine(Path.GetTempPath(), "codec.ffmpeg.tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataPath);

        Plugin = new PluginUnderTest();
        Plugin.Initialize(new TestPluginContext(_dataPath));

        // SupportedPatterns is gated on the private _ffmpegAvailable flag, so a
        // non-empty list is the observable proxy for "the probe succeeded".
        Available = Plugin.SupportedPatterns.Any();
    }

    public void Dispose()
    {
        Plugin.Shutdown();
        try { Directory.Delete(_dataPath, recursive: true); }
        catch { /* best-effort temp cleanup */ }
    }
}
