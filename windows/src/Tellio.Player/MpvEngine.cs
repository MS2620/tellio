using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tellio.Player.Interop;

namespace Tellio.Player;

public enum PlaybackStateKind { Idle, Loading, Playing, Paused, Stopped, Error }

public sealed record MediaTrack(
    int Id,
    string Type,
    string? Title,
    string? Lang,
    bool Selected,
    bool External = false)
{
    public string DisplayLabel
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Title)) parts.Add(Title);
            if (!string.IsNullOrWhiteSpace(Lang)) parts.Add(Lang.ToUpperInvariant());
            if (parts.Count == 0) parts.Add($"Track {Id}");
            return string.Join(" · ", parts);
        }
    }
}

public sealed record PlaybackLoadOptions(
    Dictionary<string, string>? HttpHeaders = null,
    bool IsLive = false,
    bool FastZapping = true,
    IReadOnlyList<string>? PreferredAudioLanguages = null,
    string? PreferredSubtitleLanguage = null,
    bool AutoSubtitles = false,
    bool UpscaleLowResolution = false,
    bool DialogueBoost = false,
    bool NightMode = false,
    double? StartPosition = null,
    string Hwdec = "auto-safe",
    string ToneMapping = "auto",
    bool SmoothMotion = false,
    bool AudioPassthrough = false);

public sealed record PlaybackStats(
    string? VideoCodec = null,
    int Width = 0,
    int Height = 0,
    double Fps = 0,
    long DroppedFrames = 0,
    string? Hwdec = null,
    double BitrateKbps = 0,
    double CacheSeconds = 0,
    string? AudioCodec = null,
    string? AudioChannels = null,
    bool UpscalingActive = false);

public sealed class MpvEngine : INotifyPropertyChanged, IDisposable
{
    private readonly object _lock = new();
    private nint _mpv;
    private nint _renderCtx;
    private GCHandle _updateCallbackHandle;
    private LibMpv.RenderUpdateCallback? _updateCallbackDelegate;
    private CancellationTokenSource? _loopCts;
    private bool _disposed;

    private PlaybackStateKind _state = PlaybackStateKind.Idle;
    private string? _errorMessage;
    private double _currentTime;
    private double _duration;
    private bool _isBuffering;
    private bool _hasFirstFrame;
    private bool _isSeekable;
    private double _volume = 1.0;
    private double _rate = 1.0;
    private bool _fillScreen;
    private List<MediaTrack> _audioTracks = [];
    private List<MediaTrack> _subtitleTracks = [];
    private string? _subtitleText;
    private PlaybackStats _stats = new();
    private bool _upscaleRequested;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? FrameReady;
    public event Action? EndedUnexpectedly;

    public string? InitError { get; private set; }
    public bool IsAvailable => _mpv != 0;

    public PlaybackStateKind State { get => _state; private set => SetField(ref _state, value, nameof(State)); }
    public string? ErrorMessage { get => _errorMessage; private set => SetField(ref _errorMessage, value, nameof(ErrorMessage)); }
    public double CurrentTime { get => _currentTime; private set => SetField(ref _currentTime, value, nameof(CurrentTime)); }
    public double Duration { get => _duration; private set => SetField(ref _duration, value, nameof(Duration)); }
    public bool IsBuffering { get => _isBuffering; private set => SetField(ref _isBuffering, value, nameof(IsBuffering)); }
    public bool HasFirstFrame { get => _hasFirstFrame; private set => SetField(ref _hasFirstFrame, value, nameof(HasFirstFrame)); }
    public bool IsSeekable { get => _isSeekable; private set => SetField(ref _isSeekable, value, nameof(IsSeekable)); }
    public List<MediaTrack> AudioTracks { get => _audioTracks; private set => SetField(ref _audioTracks, value, nameof(AudioTracks)); }
    public List<MediaTrack> SubtitleTracks { get => _subtitleTracks; private set => SetField(ref _subtitleTracks, value, nameof(SubtitleTracks)); }
    public string? SubtitleText { get => _subtitleText; private set => SetField(ref _subtitleText, value, nameof(SubtitleText)); }
    public PlaybackStats Stats { get => _stats; private set => SetField(ref _stats, value, nameof(Stats)); }
    public bool UpscaleRequested { get => _upscaleRequested; private set => SetField(ref _upscaleRequested, value, nameof(UpscaleRequested)); }

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1.5);
            lock (_lock)
            {
                if (_mpv != 0) LibMpv.SetDoubleProperty(_mpv, "volume", _volume * 100.0);
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Volume)));
        }
    }

    public double Rate
    {
        get => _rate;
        set
        {
            _rate = Math.Clamp(value, 0.25, 4.0);
            lock (_lock)
            {
                if (_mpv != 0) LibMpv.SetDoubleProperty(_mpv, "speed", _rate);
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Rate)));
        }
    }

    public bool FillScreen
    {
        get => _fillScreen;
        set
        {
            _fillScreen = value;
            lock (_lock)
            {
                if (_mpv != 0) LibMpv.SetDoubleProperty(_mpv, "panscan", value ? 1.0 : 0.0);
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FillScreen)));
        }
    }

    public MpvEngine(string logTag = "main")
    {
        if (!LibMpv.EnsureLoaded(out var loadErr))
        {
            InitError = loadErr;
            return;
        }

        _mpv = LibMpv.mpv_create();
        if (_mpv == 0)
        {
            InitError = "Failed to allocate libmpv instance.";
            return;
        }

        LibMpv.mpv_set_option_string(_mpv, "vo", "libmpv");
        LibMpv.mpv_set_option_string(_mpv, "hwdec", "auto-safe");
        LibMpv.mpv_set_option_string(_mpv, "keep-open", "yes");
        LibMpv.mpv_set_option_string(_mpv, "idle", "yes");
        LibMpv.mpv_set_option_string(_mpv, "osc", "no");
        LibMpv.mpv_set_option_string(_mpv, "osd-level", "0");
        LibMpv.mpv_set_option_string(_mpv, "sub-auto", "fuzzy");
        LibMpv.mpv_set_option_string(_mpv, "tls-verify", "no");
        LibMpv.mpv_set_option_string(_mpv, "msg-level", $"all=warn,{logTag}=info");

        int err = LibMpv.mpv_initialize(_mpv);
        if (err < 0)
        {
            InitError = LibMpv.ErrorText(err);
            LibMpv.mpv_terminate_destroy(_mpv);
            _mpv = 0;
            return;
        }

        _loopCts = new CancellationTokenSource();
        _ = Task.Run(() => EventAndTelemetryLoopAsync(_loopCts.Token));
    }

    public unsafe void AttachOpenGl(Func<string, nint> getProcAddress, object? owner = null)
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            if (_renderCtx != 0)
            {
                if (owner is not null && ReferenceEquals(_renderOwner, owner)) return;
                DetachOpenGlLocked();
            }

            LibMpv.GetProcAddressDelegate procDelegate = (_, name) => getProcAddress(name);
            var procPtr = Marshal.GetFunctionPointerForDelegate(procDelegate);
            // Keep delegate rooted for render context lifetime
            _procDelegateHolder = procDelegate;

            var apiTypePtr = Marshal.StringToCoTaskMemUTF8("opengl");
            var initParams = new LibMpv.MpvOpenGlInitParams
            {
                GetProcAddress = procPtr,
                GetProcAddressCtx = 0
            };

            var renderParams = stackalloc LibMpv.MpvRenderParam[3];
            renderParams[0] = new LibMpv.MpvRenderParam { Type = LibMpv.MpvRenderParamApiType, Data = apiTypePtr };
            renderParams[1] = new LibMpv.MpvRenderParam { Type = LibMpv.MpvRenderParamOpenGlInitParams, Data = (nint)(&initParams) };
            renderParams[2] = new LibMpv.MpvRenderParam { Type = LibMpv.MpvRenderParamInvalid, Data = 0 };

            int err = LibMpv.mpv_render_context_create(out _renderCtx, _mpv, renderParams);
            Marshal.FreeCoTaskMem(apiTypePtr);
            if (err < 0)
            {
                _renderCtx = 0;
                _renderOwner = null;
                return;
            }

            _renderOwner = owner;
            _updateCallbackDelegate = _ => FrameReady?.Invoke();
            _updateCallbackHandle = GCHandle.Alloc(_updateCallbackDelegate);
            var cbPtr = Marshal.GetFunctionPointerForDelegate(_updateCallbackDelegate);
            LibMpv.mpv_render_context_set_update_callback(_renderCtx, cbPtr, 0);
        }
    }

    private LibMpv.GetProcAddressDelegate? _procDelegateHolder;
    private object? _renderOwner;

    public void DetachOpenGl(object? owner = null)
    {
        lock (_lock)
        {
            if (owner is not null && _renderOwner is not null && !ReferenceEquals(_renderOwner, owner))
                return;
            DetachOpenGlLocked();
        }
    }

    private void DetachOpenGlLocked()
    {
        if (_renderCtx != 0)
        {
            LibMpv.mpv_render_context_set_update_callback(_renderCtx, 0, 0);
            LibMpv.mpv_render_context_free(_renderCtx);
            _renderCtx = 0;
        }
        if (_updateCallbackHandle.IsAllocated)
            _updateCallbackHandle.Free();
        _updateCallbackDelegate = null;
        _procDelegateHolder = null;
        _renderOwner = null;
    }

    public unsafe void RenderFrame(int fbo, int width, int height)
    {
        lock (_lock)
        {
            if (_renderCtx == 0 || width <= 0 || height <= 0) return;
            LibMpv.mpv_render_context_update(_renderCtx);

            var fboParam = new LibMpv.MpvOpenGlFbo { Fbo = fbo, W = width, H = height, InternalFormat = 0 };
            int flipY = 1;
            int block = 0;

            var renderParams = stackalloc LibMpv.MpvRenderParam[4];
            renderParams[0] = new LibMpv.MpvRenderParam { Type = LibMpv.MpvRenderParamOpenGlFbo, Data = (nint)(&fboParam) };
            renderParams[1] = new LibMpv.MpvRenderParam { Type = LibMpv.MpvRenderParamFlipY, Data = (nint)(&flipY) };
            renderParams[2] = new LibMpv.MpvRenderParam { Type = LibMpv.MpvRenderParamBlockForTargetTime, Data = (nint)(&block) };
            renderParams[3] = new LibMpv.MpvRenderParam { Type = LibMpv.MpvRenderParamInvalid, Data = 0 };

            LibMpv.mpv_render_context_render(_renderCtx, renderParams);
        }
    }

    public void Load(Uri url, PlaybackLoadOptions options)
    {
        lock (_lock)
        {
            if (_mpv == 0)
            {
                ErrorMessage = InitError ?? "libmpv is unavailable.";
                State = PlaybackStateKind.Error;
                return;
            }

            ErrorMessage = null;
            HasFirstFrame = false;
            IsBuffering = true;
            State = PlaybackStateKind.Loading;
            UpscaleRequested = options.UpscaleLowResolution;

            if (options.HttpHeaders is { Count: > 0 } headers)
            {
                if (headers.TryGetValue("User-Agent", out var ua))
                    LibMpv.mpv_set_property_string(_mpv, "user-agent", ua);
                var extra = headers.Where(kv => !kv.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase))
                    .Select(kv => $"{kv.Key}: {kv.Value}").ToList();
                LibMpv.mpv_set_property_string(_mpv, "http-header-fields", string.Join(",", extra));
            }
            else
            {
                LibMpv.mpv_set_property_string(_mpv, "http-header-fields", "");
            }

            if (options.IsLive)
            {
                LibMpv.mpv_set_property_string(_mpv, "cache", "yes");
                LibMpv.mpv_set_property_string(_mpv, "demuxer-max-bytes", options.FastZapping ? "8MiB" : "32MiB");
                LibMpv.mpv_set_property_string(_mpv, "demuxer-readahead-secs", options.FastZapping ? "4" : "15");
            }
            else
            {
                LibMpv.mpv_set_property_string(_mpv, "demuxer-max-bytes", "64MiB");
                LibMpv.mpv_set_property_string(_mpv, "demuxer-readahead-secs", "20");
            }

            if (options.PreferredAudioLanguages is { Count: > 0 } alang)
                LibMpv.mpv_set_property_string(_mpv, "alang", string.Join(",", alang));

            if (options.AutoSubtitles && !string.IsNullOrEmpty(options.PreferredSubtitleLanguage))
            {
                LibMpv.mpv_set_property_string(_mpv, "slang", options.PreferredSubtitleLanguage);
                LibMpv.mpv_set_property_string(_mpv, "sid", "auto");
            }
            else
            {
                LibMpv.mpv_set_property_string(_mpv, "sid", "no");
            }

            ApplyAudioShapingLocked(options.DialogueBoost, options.NightMode);
            ApplyUpscalingLocked(options.UpscaleLowResolution);
            ApplyOutputLocked(options);

            if (options.StartPosition is { } startPos and > 0 && !options.IsLive)
                LibMpv.mpv_set_property_string(_mpv, "start", startPos.ToString(System.Globalization.CultureInfo.InvariantCulture));
            else
                LibMpv.mpv_set_property_string(_mpv, "start", "none");

            LibMpv.SetFlagProperty(_mpv, "pause", false);
            LibMpv.SetDoubleProperty(_mpv, "speed", _rate);
            LibMpv.SetDoubleProperty(_mpv, "volume", _volume * 100.0);
            LibMpv.SetDoubleProperty(_mpv, "panscan", _fillScreen ? 1.0 : 0.0);

            int err = LibMpv.Command(_mpv, "loadfile", url.AbsoluteUri, "replace");
            if (err < 0)
            {
                ErrorMessage = LibMpv.ErrorText(err);
                State = PlaybackStateKind.Error;
            }
        }
    }

    public void TogglePause()
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            bool paused = LibMpv.GetFlagProperty(_mpv, "pause") ?? false;
            LibMpv.SetFlagProperty(_mpv, "pause", !paused);
            State = !paused ? PlaybackStateKind.Paused : PlaybackStateKind.Playing;
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            LibMpv.SetFlagProperty(_mpv, "pause", true);
            State = PlaybackStateKind.Paused;
        }
    }

    public void Play()
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            LibMpv.SetFlagProperty(_mpv, "pause", false);
            State = PlaybackStateKind.Playing;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (_mpv != 0) LibMpv.Command(_mpv, "stop");
            State = PlaybackStateKind.Stopped;
            HasFirstFrame = false;
            IsBuffering = false;
            CurrentTime = 0;
            Duration = 0;
            SubtitleText = null;
        }
    }

    public void SeekRelative(double seconds)
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            LibMpv.Command(_mpv, "seek", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "relative");
        }
    }

    public void SeekAbsolute(double seconds)
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            LibMpv.Command(_mpv, "seek", Math.Max(0, seconds).ToString(System.Globalization.CultureInfo.InvariantCulture), "absolute");
        }
    }

    public void SelectAudioTrack(int trackId)
    {
        lock (_lock)
        {
            if (_mpv != 0) LibMpv.SetInt64Property(_mpv, "aid", trackId);
        }
    }

    public void SelectSubtitleTrack(int? trackId)
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            if (trackId.HasValue) LibMpv.SetInt64Property(_mpv, "sid", trackId.Value);
            else LibMpv.mpv_set_property_string(_mpv, "sid", "no");
        }
    }

    public void AddExternalSubtitle(Uri subtitleUrl, string? title = null, string? lang = null)
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            LibMpv.Command(_mpv, "sub-add", subtitleUrl.AbsoluteUri, "select", title ?? "Addon", lang ?? "");
        }
    }

    public void UpdateAudioShaping(bool dialogueBoost, bool nightMode)
    {
        lock (_lock) ApplyAudioShapingLocked(dialogueBoost, nightMode);
    }

    private void ApplyAudioShapingLocked(bool dialogueBoost, bool nightMode)
    {
        if (_mpv == 0) return;
        var filters = new List<string>();
        if (dialogueBoost)
        {
            // Boost speech presence band (1kHz - 3.5kHz) and slightly compress peaks
            filters.Add("lavfi=[equalizer=f=2200:t=q:w=1.2:g=6]");
        }
        if (nightMode)
        {
            filters.Add("lavfi=[acompressor=threshold=-20dB:ratio=4:attack=10:release=150]");
        }
        LibMpv.mpv_set_property_string(_mpv, "af", string.Join(",", filters));
    }

    /// <summary>Decoder, HDR tone mapping, frame timing and audio passthrough, from Settings → Playback.</summary>
    private void ApplyOutputLocked(PlaybackLoadOptions options)
    {
        string hwdec = options.Hwdec is "auto-safe" or "d3d11va" or "no" ? options.Hwdec : "auto-safe";
        LibMpv.mpv_set_property_string(_mpv, "hwdec", hwdec);

        string tone = options.ToneMapping is "auto" or "spline" or "bt.2390" or "reinhard" or "clip" ? options.ToneMapping : "auto";
        LibMpv.mpv_set_property_string(_mpv, "tone-mapping", tone);

        if (options.SmoothMotion && !options.IsLive)
        {
            LibMpv.mpv_set_property_string(_mpv, "video-sync", "display-resample");
            LibMpv.mpv_set_property_string(_mpv, "interpolation", "yes");
            LibMpv.mpv_set_property_string(_mpv, "tscale", "oversample");
        }
        else
        {
            LibMpv.mpv_set_property_string(_mpv, "video-sync", "audio");
            LibMpv.mpv_set_property_string(_mpv, "interpolation", "no");
        }

        LibMpv.mpv_set_property_string(_mpv, "audio-spdif", options.AudioPassthrough ? "ac3,eac3,dts,dts-hd,truehd" : "");
    }

    private void ApplyUpscalingLocked(bool upscale)
    {
        if (_mpv == 0) return;
        if (upscale)
        {
            LibMpv.mpv_set_property_string(_mpv, "scale", "ewa_lanczossharp");
            var shaderDir = Path.Combine(AppContext.BaseDirectory, "Native", "shaders");
            var anime4k = Path.Combine(shaderDir, "Anime4K_Upscale_CNN_x2_M.glsl");
            if (File.Exists(anime4k))
                LibMpv.mpv_set_property_string(_mpv, "glsl-shaders", anime4k);
        }
        else
        {
            LibMpv.mpv_set_property_string(_mpv, "scale", "bilinear");
            LibMpv.mpv_set_property_string(_mpv, "glsl-shaders", "");
        }
    }

    private async Task EventAndTelemetryLoopAsync(CancellationToken ct)
    {
        var lastStats = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            bool hasMpv;
            lock (_lock) hasMpv = _mpv != 0 && !_disposed;
            if (!hasMpv) break;

            // Drain mpv events
            while (!ct.IsCancellationRequested)
            {
                int evId = -1;
                int evErr = 0;
                lock (_lock)
                {
                    if (_mpv == 0) break;
                    if (!TryPollNextEvent(out evId, out evErr)) break;
                }

                switch (evId)
                {
                    case LibMpv.MpvEventFileLoaded:
                    case LibMpv.MpvEventPlaybackRestart:
                    case LibMpv.MpvEventVideoReconfig:
                        HasFirstFrame = true;
                        IsBuffering = false;
                        State = (LibMpv.GetFlagProperty(_mpv, "pause") ?? false) ? PlaybackStateKind.Paused : PlaybackStateKind.Playing;
                        RefreshTracks();
                        break;
                    case LibMpv.MpvEventEndFile:
                        if (evErr < 0)
                        {
                            ErrorMessage = LibMpv.ErrorText(evErr);
                            State = PlaybackStateKind.Error;
                        }
                        else if (State == PlaybackStateKind.Playing || State == PlaybackStateKind.Loading)
                        {
                            State = PlaybackStateKind.Stopped;
                            EndedUnexpectedly?.Invoke();
                        }
                        break;
                    case LibMpv.MpvEventShutdown:
                        return;
                }
            }

            if (DateTimeOffset.UtcNow - lastStats > TimeSpan.FromMilliseconds(250))
            {
                lastStats = DateTimeOffset.UtcNow;
                PollProperties();
            }

            try { await Task.Delay(100, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private unsafe bool TryPollNextEvent(out int eventId, out int error)
    {
        var evPtr = LibMpv.mpv_wait_event(_mpv, 0);
        if (evPtr == null || evPtr->EventId == LibMpv.MpvEventNone)
        {
            eventId = LibMpv.MpvEventNone;
            error = 0;
            return false;
        }
        eventId = evPtr->EventId;
        error = evPtr->Error;
        return true;
    }

    private sealed record RawTrack(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("lang")] string? Lang,
        [property: JsonPropertyName("selected")] bool Selected,
        [property: JsonPropertyName("external")] bool External);

    private void RefreshTracks()
    {
        string? json;
        lock (_lock) json = LibMpv.GetStringProperty(_mpv, "track-list");
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            var raw = JsonSerializer.Deserialize<List<RawTrack>>(json) ?? [];
            AudioTracks = raw.Where(t => t.Type == "audio")
                .Select(t => new MediaTrack(t.Id, t.Type, t.Title, t.Lang, t.Selected, t.External)).ToList();
            SubtitleTracks = raw.Where(t => t.Type == "sub")
                .Select(t => new MediaTrack(t.Id, t.Type, t.Title, t.Lang, t.Selected, t.External)).ToList();
        }
        catch { }
    }

    private void PollProperties()
    {
        lock (_lock)
        {
            if (_mpv == 0) return;
            if (LibMpv.GetDoubleProperty(_mpv, "time-pos") is { } pos) CurrentTime = pos;
            if (LibMpv.GetDoubleProperty(_mpv, "duration") is { } dur) Duration = dur;
            if (LibMpv.GetFlagProperty(_mpv, "seekable") is { } seek) IsSeekable = seek;
            if (LibMpv.GetFlagProperty(_mpv, "paused-for-cache") is { } buf && HasFirstFrame) IsBuffering = buf;
            if (LibMpv.GetFlagProperty(_mpv, "pause") is { } paused && HasFirstFrame && State != PlaybackStateKind.Error)
                State = paused ? PlaybackStateKind.Paused : PlaybackStateKind.Playing;

            var sub = LibMpv.GetStringProperty(_mpv, "sub-text");
            SubtitleText = string.IsNullOrWhiteSpace(sub) ? null : sub;

            var vCodec = LibMpv.GetStringProperty(_mpv, "video-codec");
            int w = (int)(LibMpv.GetInt64Property(_mpv, "video-params/w") ?? 0);
            int h = (int)(LibMpv.GetInt64Property(_mpv, "video-params/h") ?? 0);
            double fps = LibMpv.GetDoubleProperty(_mpv, "estimated-vf-fps") ?? LibMpv.GetDoubleProperty(_mpv, "container-fps") ?? 0;
            long dropped = LibMpv.GetInt64Property(_mpv, "frame-drop-count") ?? 0;
            var hwdec = LibMpv.GetStringProperty(_mpv, "hwdec-current");
            double bitrate = (LibMpv.GetDoubleProperty(_mpv, "video-bitrate") ?? 0) / 1000.0;
            double cacheSec = LibMpv.GetDoubleProperty(_mpv, "demuxer-cache-duration") ?? 0;
            var aCodec = LibMpv.GetStringProperty(_mpv, "audio-codec-name");
            var aCh = LibMpv.GetStringProperty(_mpv, "audio-params/channel-count");

            Stats = new PlaybackStats(
                vCodec, w, h, fps, dropped, hwdec, bitrate, cacheSec, aCodec, aCh,
                UpscaleRequested && h > 0 && h < 1080);
        }
    }

    private void SetField<T>(ref T field, T value, string name)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loopCts?.Cancel();
        DetachOpenGl();
        lock (_lock)
        {
            if (_mpv != 0)
            {
                LibMpv.mpv_terminate_destroy(_mpv);
                _mpv = 0;
            }
        }
    }
}
