using SoundBoard.PluginApi;

namespace FfmpegCodecPlugin.Tests;

/// <summary>
/// Minimal <see cref="IPluginContext"/> for driving the plugin in isolation.
/// Only <see cref="PluginDataPath"/> matters to this codec (the FFmpeg probe
/// reads it first); the optional host services are left null, which the SDK
/// permits for headless hosts.
/// </summary>
internal sealed class TestPluginContext : IPluginContext
{
    public TestPluginContext(string pluginDataPath) => PluginDataPath = pluginDataPath;

    public string PluginDataPath { get; }
    public IWindowService? WindowService => null;
    public IAudioCodecRegistry? CodecRegistry => null;
    public ISidechainRegistry? Sidechain => null;
}
