using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;

namespace Tellio.Player.Controls;

public sealed class MpvVideoView : OpenGlControlBase
{
    public static readonly StyledProperty<MpvEngine?> EngineProperty =
        AvaloniaProperty.Register<MpvVideoView, MpvEngine?>(nameof(Engine));

    public MpvEngine? Engine
    {
        get => GetValue(EngineProperty);
        set => SetValue(EngineProperty, value);
    }

    private MpvEngine? _attachedEngine;
    private GlInterface? _gl;

    static MpvVideoView()
    {
        EngineProperty.Changed.AddClassHandler<MpvVideoView>((view, _) => view.ReattachEngine());
    }

    public MpvVideoView()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
    }

    private void ReattachEngine()
    {
        if (_attachedEngine is not null)
        {
            _attachedEngine.FrameReady -= OnEngineFrameReady;
            _attachedEngine.DetachOpenGl(this);
            _attachedEngine = null;
        }

        if (Engine is { IsAvailable: true } next && _gl is not null)
        {
            _attachedEngine = next;
            _attachedEngine.AttachOpenGl(_gl.GetProcAddress, this);
            _attachedEngine.FrameReady += OnEngineFrameReady;
            RequestNextFrameRendering();
        }
    }

    private void OnEngineFrameReady()
    {
        Dispatcher.UIThread.Post(RequestNextFrameRendering, DispatcherPriority.Render);
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        _gl = gl;
        ReattachEngine();
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (_attachedEngine is not null)
        {
            _attachedEngine.FrameReady -= OnEngineFrameReady;
            _attachedEngine.DetachOpenGl(this);
            _attachedEngine = null;
        }
        _gl = null;
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        double scaling = VisualRoot?.RenderScaling ?? 1.0;
        int w = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
        int h = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));
        gl.Viewport(0, 0, w, h);

        if (_attachedEngine is { IsAvailable: true } engine)
        {
            engine.RenderFrame(fb, w, h);
        }
        else
        {
            gl.ClearColor(0f, 0f, 0f, 1f);
            gl.Clear(0x00004000); // GL_COLOR_BUFFER_BIT
        }
    }
}
