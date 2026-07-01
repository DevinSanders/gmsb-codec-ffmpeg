using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using NAudio.Wave;
using SoundBoard.PluginApi;

namespace FfmpegCodecPlugin;

/// <summary>
/// Universal <see cref="IAudioCodecPlugin"/> backed by FFmpeg's libavcodec.
/// Decodes every audio format FFmpeg recognises — MP3, OGG/Vorbis, FLAC,
/// Opus, AAC/M4A, WMA, AC3, AIFF, AMR, Matroska audio, and more — through
/// a single install. Built on
/// <a href="https://github.com/Ruslan-B/FFmpeg.AutoGen">FFmpeg.AutoGen</a>'s
/// P/Invoke bindings; the decode pipeline is format-agnostic (FFmpeg
/// auto-detects the container and picks a decoder via
/// <c>av_find_best_stream</c>) so adding new format support typically
/// just means appending an extension to <see cref="SupportedPatterns"/>.
///
/// <para><b>FFmpeg is a system dependency.</b> We don't bundle the native
/// libs (~70 MB per RID). Users install FFmpeg via their package manager
/// (winget / brew / apt) or drop <c>libavformat</c> / <c>libavcodec</c> /
/// <c>libavutil</c> / <c>libswresample</c> in the plugin's data folder.
/// <see cref="Initialize"/> probes for ffmpeg at startup; if nothing
/// works, <see cref="SupportedPatterns"/> returns empty and the host
/// loads the plugin in dormant state — no popups, no crash, no routing.</para>
///
/// <para><b>Resolver-order caveat.</b> The host's
/// <c>AudioFileReaderCrossPlatform.Create</c> is first-match-wins in
/// registration order (no priority field on
/// <see cref="IAudioCodecPlugin"/>). When BOTH this plugin and a
/// format-specific one (e.g. <c>codec.mp3</c>) are installed and both
/// claim the same extension, whichever was scanned first wins —
/// scan order is roughly alphabetical-by-folder-name, so <c>codec.ffmpeg</c>
/// will usually win over <c>codec.mp3</c>. The intended deployment is
/// <b>either</b> this plugin <b>or</b> the format-specific codecs, not
/// both. Document this on the install instructions.</para>
/// </summary>
public sealed class FfmpegCodecPlugin : IAudioCodecPlugin
{
    // The host's mixer pipeline runs at 48 kHz stereo IEEE-float. Doing
    // the resample here in the codec saves the host an extra conversion
    // hop and means our WaveFormat lines up with everything else without
    // it having to negotiate.
    private const int TargetSampleRate = 48_000;
    private const int TargetChannels   = 2;

    private bool _ffmpegAvailable;

    public string Id => "codec.ffmpeg";
    public string Name => "FFmpeg Codec";
    public string Description => "Universal audio decoder via system-installed FFmpeg. Handles MP3, OGG, FLAC, Opus, AAC, M4A, WMA, AC3, AIFF, AMR, ALAC, MKA, WebM, and more from one install. Requires ffmpeg on PATH (or side-loaded libav* libs next to the plugin).";
    public string Version => PluginVersion.OfAssembly(typeof(FfmpegCodecPlugin));
    public string Author => "Devin Sanders";

    // Every extension we advertise must be a format FFmpeg can decode
    // reliably. .wav is deliberately omitted — the host's built-in
    // WaveFileReader handles it, and the resolver's first-match-wins
    // policy means including .wav here would steal it from the built-in
    // even when FFmpeg has no advantage to offer for plain PCM.
    //
    // Empty when FFmpeg isn't available so the host's pattern matcher
    // skips this plugin entirely and falls through to format-specific
    // codecs (or the .wav built-in).
    public IEnumerable<string> SupportedPatterns => _ffmpegAvailable
        ? new[]
        {
            ".mp3",
            ".ogg", ".oga",
            ".flac",
            ".opus",
            ".aac", ".m4a", ".m4b", ".mp4",
            ".wma",
            ".aiff", ".aif",
            ".ac3",
            ".amr",
            ".mka",   // Matroska audio
            ".webm",  // WebM (Matroska subset, typically Opus or Vorbis)
            ".alac",  // raw ALAC (typically inside .m4a but some users keep loose)
        }
        : Array.Empty<string>();

    // MIME types corresponding to the above extensions. The host's
    // IAudioCodecRegistry uses these so transport plugins (gmsb-codec-
    // webstream) can dispatch HTTP byte-streams by Content-Type. We
    // currently report SupportsStreamInput=false (see below) so the
    // registry's stream-input lookup will skip us — but the catalog
    // entry is still useful for diagnostics and future non-streaming
    // consumers.
    public IEnumerable<string> SupportedContentTypes => _ffmpegAvailable
        ? new[]
        {
            "audio/mpeg",                                                    // mp3
            "audio/ogg", "application/ogg",                                  // ogg vorbis
            "audio/flac", "audio/x-flac",                                    // flac
            "audio/opus",                                                    // opus
            "audio/aac", "audio/mp4", "audio/x-m4a", "audio/mp4a-latm",      // aac / m4a
            "audio/x-ms-wma",                                                // wma
            "audio/aiff", "audio/x-aiff",                                    // aiff
            "audio/ac3",                                                     // ac3
            "audio/eac3",                                                    // E-AC-3 / Dolby Digital Plus
            "audio/amr", "audio/3gpp",                                       // amr (3GPP is the standard container)
            "audio/matroska", "audio/x-matroska",                            // mka (and webm — same container family)
            "audio/webm",                                                    // webm audio
        }
        : Array.Empty<string>();

    // TODO: implement Stream input via FFmpeg AVIO custom-IO callbacks
    // (avio_alloc_context with read/seek delegates wrapping a managed
    // Stream, then avformat_open_input with a NULL URL). Until that
    // lands, leave SupportsStreamInput = false so codec.webstream
    // doesn't try to dispatch HTTP byte streams here.
    public bool SupportsStreamInput => false;

    public WaveStream CreateStream(string source)
    {
        if (!_ffmpegAvailable)
            throw new InvalidOperationException(
                "FFmpeg was not detected at startup. Install ffmpeg via your platform's package manager " +
                "(winget install Gyan.FFmpeg / brew install ffmpeg / apt install ffmpeg) or drop the " +
                "libavformat / libavcodec / libavutil / libswresample libs next to this plugin's folder.");

        return new FfmpegWaveStream(source, TargetSampleRate, TargetChannels);
    }

    public void Initialize(IPluginContext context)
    {
        _ffmpegAvailable = TryProbeFfmpeg(context.PluginDataPath);
        if (!_ffmpegAvailable)
        {
            // No host logger is exposed via IPluginContext, so emit a one-
            // liner to stderr — visible in the host's console / debug output.
            // The failure mode for users is silent (the host just won't
            // route anything here); the stderr line is for devs investigating.
            Console.Error.WriteLine(
                "[codec.ffmpeg] FFmpeg native libraries not found; routing skipped. " +
                "Install via your platform's package manager or side-load the libs next to the plugin folder.");
        }
    }

    public void Shutdown() { }

    // ---- FFmpeg probe ------------------------------------------------------

    /// <summary>
    /// Walks a list of candidate native-library directories and returns true
    /// at the first one the core FFmpeg libs load from. On success
    /// <see cref="ffmpeg.RootPath"/> is left pointing at the winning folder
    /// so subsequent P/Invoke calls load from there.
    /// </summary>
    private static bool TryProbeFfmpeg(string pluginDataPath)
    {
        foreach (var candidate in EnumerateCandidatePaths(pluginDataPath))
        {
            if (CanLoadFrom(candidate))
            {
                ffmpeg.RootPath = candidate;
                return true;
            }
        }
        return false;
    }

    private static IEnumerable<string> EnumerateCandidatePaths(string pluginDataPath)
    {
        // Plugin-relative locations come first so an explicit side-load
        // always beats whatever happens to be on the system PATH. This is
        // also the only way to support users who can't (or won't) install
        // ffmpeg globally.
        if (!string.IsNullOrEmpty(pluginDataPath)) yield return pluginDataPath;

        var asmDir = Path.GetDirectoryName(typeof(FfmpegCodecPlugin).Assembly.Location);
        if (!string.IsNullOrEmpty(asmDir)) yield return asmDir!;

        // Empty string = let the OS loader resolve via PATH / LD_LIBRARY_PATH /
        // DYLD_LIBRARY_PATH. This is the common case after winget/brew/apt.
        yield return string.Empty;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // Gyan.dev's portable build (the one `winget install Gyan.FFmpeg`
            // delivers) typically ends up under one of these.
            yield return @"C:\Program Files\ffmpeg\bin";
            yield return @"C:\ffmpeg\bin";
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
                yield return Path.Combine(localAppData, "Microsoft", "WinGet", "Links");
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            yield return "/opt/homebrew/lib";  // Apple Silicon brew
            yield return "/usr/local/lib";     // Intel brew
            yield return "/usr/lib";
        }
        else
        {
            yield return "/usr/lib/x86_64-linux-gnu"; // Debian/Ubuntu multiarch
            yield return "/usr/lib64";                // Fedora/RHEL
            yield return "/usr/local/lib";
            yield return "/usr/lib";
        }
    }

    /// <summary>
    /// Returns true when the core FFmpeg native libraries can be loaded from
    /// <paramref name="directory"/> (empty string = let the OS loader resolve
    /// via PATH / LD_LIBRARY_PATH / DYLD_LIBRARY_PATH).
    ///
    /// <para><b>Why not just set <see cref="ffmpeg.RootPath"/> and call
    /// <c>av_version_info()</c>?</b> FFmpeg.AutoGen binds each function the
    /// first time it's invoked and caches the result process-wide. That cache
    /// is NOT keyed on <see cref="ffmpeg.RootPath"/>, so the very first probe
    /// attempt — even a failing one against a directory with no libs — poisons
    /// every later attempt: subsequent candidates throw
    /// <c>NotSupportedException</c> regardless of whether the libs are present.
    /// Since <c>pluginDataPath</c> is tried first and rarely contains the libs,
    /// routing the probe through FFmpeg.AutoGen meant the common case
    /// (ffmpeg on PATH) never resolved.</para>
    ///
    /// <para><see cref="NativeLibrary.TryLoad(string, out IntPtr)"/> carries no
    /// such global state, so we can test each candidate independently and only
    /// hand the winning directory to <see cref="ffmpeg.RootPath"/> afterwards —
    /// FFmpeg.AutoGen's first real call then binds against the correct path.
    /// Loading the top-level <c>avformat</c> by absolute path also pulls its
    /// siblings (<c>avcodec</c> / <c>avutil</c> / <c>swresample</c>) from the
    /// same directory via the OS's altered-search-path rules, so one probe
    /// covers the whole set.</para>
    /// </summary>
    private static bool CanLoadFrom(string directory)
    {
        // Filename for the avformat major FFmpeg.AutoGen 8.x targets (e.g.
        // avformat-62.dll). Reading it from LibraryVersionMap keeps us in
        // lockstep with the binding version rather than hard-coding "62".
        if (!ffmpeg.LibraryVersionMap.TryGetValue("avformat", out int version))
            return false;

        string file = NativeLibraryFileName("avformat", version);
        string target = string.IsNullOrEmpty(directory) ? file : Path.Combine(directory, file);

        try
        {
            // TryLoad with an absolute path resolves the DLL's dependencies
            // from its own directory; with a bare filename it searches the
            // standard OS load paths (PATH / LD_LIBRARY_PATH / DYLD_*).
            if (NativeLibrary.TryLoad(target, out IntPtr handle))
            {
                NativeLibrary.Free(handle);
                return true;
            }
        }
        catch
        {
            // Bad path chars, wrong-arch image (BadImageFormatException), etc.
            // — treat as "not loadable here" and move to the next candidate.
        }
        return false;
    }

    private static string NativeLibraryFileName(string lib, int version)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return $"{lib}-{version}.dll";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return $"lib{lib}.{version}.dylib";
        return $"lib{lib}.so.{version}";
    }
}

/// <summary>
/// Bridges an FFmpeg decode pipeline (demux → decode → resample) to NAudio's
/// <see cref="WaveStream"/>. Always emits 48 kHz IEEE-float stereo, matching
/// the host mixer's working format.
///
/// <para>Owns one each of <c>AVFormatContext</c>, <c>AVCodecContext</c>,
/// <c>SwrContext</c>, <c>AVPacket</c>, and <c>AVFrame</c> — all allocated in
/// the constructor and reused across every <see cref="Read"/> call. The only
/// managed allocation made during playback is the pre-sized resample byte
/// buffer (also constructor-allocated), so the audio thread is alloc-free.</para>
/// </summary>
internal sealed unsafe class FfmpegWaveStream : WaveStream
{
    // ---- Native state (all owned; freed in DisposeNative) ------------------
    private AVFormatContext* _format;
    private AVCodecContext*  _codec;
    private SwrContext*      _swr;
    private AVPacket*        _packet;
    private AVFrame*         _frame;

    // ---- Static across the stream's lifetime -------------------------------
    private readonly int  _streamIndex;
    private readonly int  _outputChannels;
    private readonly int  _bytesPerOutputSample = sizeof(float);
    private readonly long _length;

    // Output buffer for swr_convert. Sized once (constructor); the resample
    // ratio is bounded so we never need to grow it.
    private readonly byte[] _resampleBuffer;

    // Slice of _resampleBuffer holding samples produced by the most recent
    // resample step but not yet copied into a Read caller's buffer. When
    // _overflowCount > 0 the next Read drains from here before pulling more
    // frames.
    private int _overflowOffset;
    private int _overflowCount;

    // EOS tracking — once true we stop pumping and return 0 forever.
    private bool _decoderDrained;
    // We send a single NULL packet to flush the decoder at container EOF;
    // this guards against sending it twice (which would be a usage error).
    private bool _packetEofSent;

    // Position in *output bytes*. Derived from samples actually delivered
    // rather than the container's PTS clock — the host reads Position on
    // every UI tick, and chasing PTS rounding errors across format / codec /
    // swr time bases each call is more pain than it's worth.
    private long _outputPosition;

    private bool _disposed;

    public override WaveFormat WaveFormat { get; }

    public FfmpegWaveStream(string source, int targetSampleRate, int targetChannels)
    {
        WaveFormat       = WaveFormat.CreateIeeeFloatWaveFormat(targetSampleRate, targetChannels);
        _outputChannels  = targetChannels;

        try
        {
            // --- Open container -------------------------------------------------
            AVFormatContext* fmt = null;
            Check(ffmpeg.avformat_open_input(&fmt, source, null, null), "avformat_open_input");
            _format = fmt;
            Check(ffmpeg.avformat_find_stream_info(_format, null), "avformat_find_stream_info");

            // --- Pick the best audio stream ------------------------------------
            AVCodec* decoder = null;
            int streamIndex = ffmpeg.av_find_best_stream(
                _format, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, &decoder, 0);
            if (streamIndex < 0 || decoder == null)
                throw new InvalidOperationException($"No decodable audio stream found in '{source}'.");
            _streamIndex = streamIndex;

            // --- Open the decoder ----------------------------------------------
            _codec = ffmpeg.avcodec_alloc_context3(decoder);
            if (_codec == null) throw new OutOfMemoryException("avcodec_alloc_context3 returned null.");

            var streamPtr = _format->streams[streamIndex];
            Check(ffmpeg.avcodec_parameters_to_context(_codec, streamPtr->codecpar),
                "avcodec_parameters_to_context");
            Check(ffmpeg.avcodec_open2(_codec, decoder, null), "avcodec_open2");

            // --- Resampler: <whatever the file is> → 48 kHz stereo IEEE-float --
            //
            // FFmpeg 5+ uses the AVChannelLayout struct instead of the old
            // uint64 channel-mask field; av_channel_layout_default(&out, N)
            // fills in the canonical layout for N channels. The decoder side
            // is whatever the codec context reports.
            AVChannelLayout outLayout;
            ffmpeg.av_channel_layout_default(&outLayout, targetChannels);

            AVChannelLayout inLayout;
            Check(ffmpeg.av_channel_layout_copy(&inLayout, &_codec->ch_layout),
                "av_channel_layout_copy");

            SwrContext* swr = null;
            Check(ffmpeg.swr_alloc_set_opts2(
                    &swr,
                    &outLayout, AVSampleFormat.AV_SAMPLE_FMT_FLT, targetSampleRate,
                    &inLayout,  _codec->sample_fmt,                _codec->sample_rate,
                    0, null),
                "swr_alloc_set_opts2");
            _swr = swr;
            Check(ffmpeg.swr_init(_swr), "swr_init");

            // swr_alloc_set_opts2 copies the layouts internally; ours can
            // release any heap state they allocated.
            ffmpeg.av_channel_layout_uninit(&inLayout);
            ffmpeg.av_channel_layout_uninit(&outLayout);

            // --- Reused packet / frame -----------------------------------------
            _packet = ffmpeg.av_packet_alloc();
            _frame  = ffmpeg.av_frame_alloc();
            if (_packet == null || _frame == null)
                throw new OutOfMemoryException("av_packet_alloc / av_frame_alloc returned null.");

            // --- Resample output buffer size -----------------------------------
            // Most compressed audio codecs deliver 1024–2048 samples per
            // frame (AAC = 1024, Vorbis = up to 2048, Opus ≤ 5760 but typically
            // 960 for 20 ms frames, MP3 = 1152). Even resampling the widest
            // common ratio (e.g. 22.05 kHz → 48 kHz, ~2.18×) bounds one frame's
            // worth of resampler output at well under 8192 samples per channel,
            // so this ceiling never needs to grow.
            const int maxOutSamplesPerChannel = 8192;
            _resampleBuffer = new byte[maxOutSamplesPerChannel * targetChannels * _bytesPerOutputSample];

            // --- Total length in output bytes ----------------------------------
            // AVFormatContext.duration is in AV_TIME_BASE units (microseconds).
            // Containers that don't report a duration (rare for the common
            // file formats; more frequent for raw-stream containers and live
            // network sources) get _length = 0 — playback still works; the
            // host just doesn't get a scrub-slider range.
            long durationUs = _format->duration;
            if (durationUs > 0)
            {
                double seconds = durationUs / (double)ffmpeg.AV_TIME_BASE;
                _length = (long)(seconds * WaveFormat.AverageBytesPerSecond);
            }
        }
        catch
        {
            // Constructor failure has to release any contexts we'd already
            // allocated. After this point WaveStream's Dispose will run via
            // the host's `using` so we don't double-free.
            DisposeNative();
            throw;
        }
    }

    public override long Length => _length;

    public override long Position
    {
        get => _outputPosition;
        set
        {
            if (_disposed) return;
            if (value < 0) value = 0;

            // Output-byte → seconds → AV_TIME_BASE units. Seeking with
            // stream_index = -1 tells FFmpeg the timestamp is in AV_TIME_BASE
            // (microseconds), which is what we just computed.
            double seconds = value / (double)WaveFormat.AverageBytesPerSecond;
            long ts = (long)(seconds * ffmpeg.AV_TIME_BASE);

            // AVSEEK_FLAG_BACKWARD asks for a keyframe at-or-before the
            // requested timestamp — necessary for any block-coded format
            // (AAC, MP3, Vorbis, etc.) where the decoder can't pick up
            // mid-frame and needs the prior keyframe to resync.
            int err = ffmpeg.av_seek_frame(_format, -1, ts, ffmpeg.AVSEEK_FLAG_BACKWARD);
            if (err < 0) return; // best-effort: don't throw from the UI thread

            // Drop everything still in flight from before the seek.
            ffmpeg.avcodec_flush_buffers(_codec);
            _overflowOffset = 0;
            _overflowCount  = 0;
            _decoderDrained = false;
            _packetEofSent  = false;
            _outputPosition = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_disposed || count <= 0) return 0;

        int totalWritten = 0;
        while (count > 0)
        {
            // Drain whatever's still in the resample buffer first.
            if (_overflowCount > 0)
            {
                int copy = Math.Min(_overflowCount, count);
                Buffer.BlockCopy(_resampleBuffer, _overflowOffset, buffer, offset, copy);
                offset          += copy;
                count           -= copy;
                _overflowOffset += copy;
                _overflowCount  -= copy;
                totalWritten    += copy;
                _outputPosition += copy;
                continue;
            }

            if (_decoderDrained) break;

            // Pump the next decoded+resampled frame into _resampleBuffer.
            if (!FillResampleBuffer()) break;
        }

        return totalWritten;
    }

    /// <summary>
    /// Receives the next decoded frame, resamples it into
    /// <see cref="_resampleBuffer"/>, and returns <c>true</c>. Returns
    /// <c>false</c> only at true end-of-stream (and sets
    /// <see cref="_decoderDrained"/>).
    /// </summary>
    private bool FillResampleBuffer()
    {
        while (true)
        {
            int ret = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (ret == 0)
            {
                ResampleFrame();
                ffmpeg.av_frame_unref(_frame);
                if (_overflowCount > 0) return true;
                // Resampler buffered everything internally — loop and try
                // to pull the next frame to coax samples out of it.
                continue;
            }
            if (ret == ffmpeg.AVERROR_EOF)
            {
                // Decoder fully drained — there may still be a tail in the
                // resampler. Flush it; that's our last batch of samples.
                FlushResampler();
                _decoderDrained = true;
                return _overflowCount > 0;
            }
            if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                if (!SendNextPacket())
                {
                    _decoderDrained = true;
                    return false;
                }
                continue;
            }
            // Any other negative return = decode error. Don't throw from
            // the audio thread; treat as EOS.
            _decoderDrained = true;
            return false;
        }
    }

    /// <summary>
    /// Pulls packets from the container, skipping ones that belong to
    /// other streams, and sends the first matching one to the decoder.
    /// At container EOF sends a single NULL flush-packet and returns
    /// <c>true</c>; subsequent calls return <c>false</c>.
    /// </summary>
    private bool SendNextPacket()
    {
        while (true)
        {
            int ret = ffmpeg.av_read_frame(_format, _packet);
            if (ret < 0)
            {
                if (_packetEofSent) return false;
                _packetEofSent = true;
                ffmpeg.avcodec_send_packet(_codec, null); // signal end-of-stream
                return true;
            }

            if (_packet->stream_index != _streamIndex)
            {
                ffmpeg.av_packet_unref(_packet);
                continue;
            }

            int sendRet = ffmpeg.avcodec_send_packet(_codec, _packet);
            ffmpeg.av_packet_unref(_packet);
            // EAGAIN here means the decoder's input buffer is full but it
            // has frames ready to receive — that's fine, the caller will
            // come back via receive_frame.
            if (sendRet < 0 && sendRet != ffmpeg.AVERROR(ffmpeg.EAGAIN)) return false;
            return true;
        }
    }

    /// <summary>
    /// Resamples whatever's currently in <see cref="_frame"/> into the
    /// pre-allocated <see cref="_resampleBuffer"/>. Updates
    /// <see cref="_overflowOffset"/> / <see cref="_overflowCount"/>.
    /// </summary>
    private void ResampleFrame()
    {
        int outCapacitySamples = _resampleBuffer.Length / (_outputChannels * _bytesPerOutputSample);

        fixed (byte* outBase = _resampleBuffer)
        {
            byte*  outPtr    = outBase;
            byte** outPlanes = &outPtr; // FLT is interleaved → single output plane

            int produced = ffmpeg.swr_convert(
                _swr,
                outPlanes, outCapacitySamples,
                _frame->extended_data, _frame->nb_samples);

            _overflowOffset = 0;
            _overflowCount  = produced > 0
                ? produced * _outputChannels * _bytesPerOutputSample
                : 0;
        }
    }

    /// <summary>
    /// Drains the resampler's internal buffer after the decoder has reported
    /// EOF. Equivalent to <c>swr_convert(swr, out, cap, NULL, 0)</c>.
    /// </summary>
    private void FlushResampler()
    {
        int outCapacitySamples = _resampleBuffer.Length / (_outputChannels * _bytesPerOutputSample);

        fixed (byte* outBase = _resampleBuffer)
        {
            byte*  outPtr    = outBase;
            byte** outPlanes = &outPtr;

            int produced = ffmpeg.swr_convert(_swr, outPlanes, outCapacitySamples, null, 0);
            _overflowOffset = 0;
            _overflowCount  = produced > 0
                ? produced * _outputChannels * _bytesPerOutputSample
                : 0;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            DisposeNative();
            _disposed = true;
        }
        base.Dispose(disposing);
    }

    private void DisposeNative()
    {
        // av_frame_free / av_packet_free / swr_free / avformat_close_input
        // all take pointer-to-pointer and NULL out the caller's handle on
        // return. We copy the field to a local so &local has a stable
        // address (pointer fields on classes can move during GC).
        if (_frame != null)
        {
            AVFrame* p = _frame;
            ffmpeg.av_frame_free(&p);
            _frame = null;
        }
        if (_packet != null)
        {
            AVPacket* p = _packet;
            ffmpeg.av_packet_free(&p);
            _packet = null;
        }
        if (_swr != null)
        {
            SwrContext* p = _swr;
            ffmpeg.swr_free(&p);
            _swr = null;
        }
        if (_codec != null)
        {
            AVCodecContext* p = _codec;
            ffmpeg.avcodec_free_context(&p);
            _codec = null;
        }
        if (_format != null)
        {
            AVFormatContext* p = _format;
            ffmpeg.avformat_close_input(&p);
            _format = null;
        }
    }

    // ---- Helpers -----------------------------------------------------------

    private static void Check(int ret, string op)
    {
        if (ret >= 0) return;
        throw new InvalidOperationException($"FFmpeg {op} failed ({ret}): {ErrorToString(ret)}");
    }

    private static string ErrorToString(int err)
    {
        const ulong bufSize = 256;
        byte* buf = stackalloc byte[(int)bufSize];
        if (ffmpeg.av_strerror(err, buf, bufSize) == 0)
            return Marshal.PtrToStringAnsi((IntPtr)buf) ?? $"err={err}";
        return $"err={err}";
    }
}
