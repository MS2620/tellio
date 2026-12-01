using Avalonia.Controls;
using Avalonia.Media;

namespace Tellio.App.Services;

public static class Icons
{
    public const string Home = "M3 10.5L12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6h-6v6H4a1 1 0 0 1-1-1z";
    public const string Film = "M4 4h16a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1zm3 2v3h2V6H7zm8 0v3h2V6h-2zM7 15v3h2v-3H7zm8 0v3h2v-3h-2zM4 11v2h16v-2H4z";
    public const string Tv = "M3 6a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6zm5 14h8v-1.5H8V20z";
    public const string Live = "M12 10a2 2 0 1 0 0 4 2 2 0 0 0 0-4zm-4.95-2.95a7 7 0 0 0 0 9.9l1.41-1.41a5 5 0 0 1 0-7.08L7.05 7.05zm9.9 0l-1.41 1.41a5 5 0 0 1 0 7.08l1.41 1.41a7 7 0 0 0 0-9.9zm2.83-2.83l-1.41 1.41a9 9 0 0 1 0 12.74l1.41 1.41a11 11 0 0 0 0-15.56zm-15.56 0a11 11 0 0 0 0 15.56l1.41-1.41a9 9 0 0 1 0-12.74L4.22 4.22z";
    public const string Sports = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm1 2.07a8 8 0 0 1 6.72 5.93H15.5l-2.5-3.4V4.07zM11 4.07v2.53L8.5 10H4.28A8 8 0 0 1 11 4.07zM4.07 12h4.18l1.55 3.65-2.6 2.8A8 8 0 0 1 4.07 12zm7.93 7.93c-1.08 0-2.12-.21-3.07-.6L11.4 16.6h1.2l2.47 2.73c-.95.39-1.99.6-3.07.6zm4.8-1.48l-2.6-2.8L15.75 12h4.18a8 8 0 0 1-3.13 6.45z";
    public const string Calendar = "M6 2v2H4a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2h-2V2h-2v2H8V2H6zm14 8H4v10h16V10z";
    public const string Search = "M10.5 3a7.5 7.5 0 1 0 4.74 13.3l4.23 4.23 1.41-1.41-4.23-4.23A7.5 7.5 0 0 0 10.5 3zm0 2a5.5 5.5 0 1 1 0 11 5.5 5.5 0 0 1 0-11z";
    public const string Settings = "M12 8.6A3.4 3.4 0 1 0 12 15.4 3.4 3.4 0 0 0 12 8.6zm8.94 4.4c.04-.33.06-.66.06-1s-.02-.67-.06-1l2.03-1.58a.5.5 0 0 0 .12-.64l-1.92-3.32a.5.5 0 0 0-.61-.22l-2.39.96a7.3 7.3 0 0 0-1.73-1l-.36-2.54A.5.5 0 0 0 15.5 2h-3.84a.5.5 0 0 0-.49.42l-.36 2.54a7.3 7.3 0 0 0-1.73 1l-2.39-.96a.5.5 0 0 0-.61.22L4.16 8.54a.5.5 0 0 0 .12.64L6.31 10.76c-.04.33-.06.66-.06 1s.02.67.06 1l-2.03 1.58a.5.5 0 0 0-.12.64l1.92 3.32a.5.5 0 0 0 .61.22l2.39-.96c.53.4 1.11.74 1.73 1l.36 2.54a.5.5 0 0 0 .49.42h3.84a.5.5 0 0 0 .49-.42l.36-2.54c.62-.26 1.2-.6 1.73-1l2.39.96a.5.5 0 0 0 .61-.22l1.92-3.32a.5.5 0 0 0-.12-.64L20.94 13z";
    public const string Play = "M6 4.5v15l13-7.5-13-7.5z";
    public const string Pause = "M6 5h4v14H6V5zm8 0h4v14h-4V5z";
    public const string Star = "M12 2l2.9 6.26L22 9.27l-5 4.87 1.18 6.88L12 17.77l-6.18 3.25L7 14.14 2 9.27l7.1-1.01L12 2z";
    public const string Plus = "M11 4h2v7h7v2h-7v7h-2v-7H4v-2h7V4z";
    public const string Check = "M9.5 16.2L4.8 11.5l-1.4 1.4 6.1 6.1 11-11-1.4-1.4-9.6 9.6z";
    public const string Lock = "M6 10V8a6 6 0 1 1 12 0v2h1a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2h1zm2 0h8V8a4 4 0 1 0-8 0v2z";
    public const string Folder = "M3 5a2 2 0 0 1 2-2h5l2 2h7a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5z";
    public const string ChevronRight = "M9.3 6.3l1.4-1.4L17.8 12l-7.1 7.1-1.4-1.4L15 12z";
    public const string ChevronLeft = "M14.7 6.3L13.3 4.9 6.2 12l7.1 7.1 1.4-1.4L9 12z";
    public const string Captions = "M4 5h16a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zm3 5v4h4v-1.5H8.5v-1H11V10H7zm6 0v4h4v-1.5h-2.5v-1H17V10h-4z";
    public const string Speaker = "M3 9v6h4l5 5V4L7 9H3zm13.5 3A4.5 4.5 0 0 0 14 7.97v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z";
    public const string Aspect = "M3 5h18a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H3a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2zm2 3v8h14V8H5z";
    public const string Stats = "M4 19h3V10H4v9zm6 0h3V5h-3v14zm6 0h3v-6h-3v6z";
    public const string Multiview = "M3 4h8v7H3V4zm10 0h8v7h-8V4zM3 13h8v7H3v-7zm10 0h8v7h-8v-7z";
    public const string Fullscreen = "M3 3h6v2H5v4H3V3zm12 0h6v6h-2V5h-4V3zM3 15h2v4h4v2H3v-6zm16 4v-4h2v6h-6v-2h4z";
    public const string Link = "M3.9 12a5 5 0 0 1 5-5h4v2H8.9a3 3 0 1 0 0 6h4v2h-4a5 5 0 0 1-5-5zm4.1 1h8v-2H8v2zm7.1-6h-4v2h4a3 3 0 1 1 0 6h-4v2h4a5 5 0 0 0 0-10z";
    public const string Bell = "M12 22a2 2 0 0 0 2-2h-4a2 2 0 0 0 2 2zm6-6v-5a6 6 0 1 0-12 0v5l-2 2v1h16v-1l-2-2z";
    public const string Refresh = "M17.65 6.35A7.96 7.96 0 0 0 12 4a8 8 0 1 0 7.75 10h-2.1A6 6 0 1 1 12 6c1.66 0 3.14.69 4.22 1.78L13 11h7V4l-2.35 2.35z";
    public const string Trash = "M6 7h12v13a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2V7zm3-4h6l1 1h4v2H4V4h4l1-1z";
    public const string Globe = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm6.93 6h-2.95a15.7 15.7 0 0 0-1.38-3.56A8.03 8.03 0 0 1 18.93 8zM12 4.04c.83 1.2 1.48 2.53 1.91 3.96h-3.82c.43-1.43 1.08-2.76 1.91-3.96zM4.26 14a8.1 8.1 0 0 1 0-4h3.38a16.5 16.5 0 0 0 0 4H4.26zm.81 2h2.95c.32 1.25.78 2.45 1.38 3.56A8.03 8.03 0 0 1 5.07 16zm2.95-8H5.07a8.03 8.03 0 0 1 4.33-3.56C8.8 5.55 8.34 6.75 8.02 8zM12 19.96c-.83-1.2-1.48-2.53-1.91-3.96h3.82c-.43 1.43-1.08 2.76-1.91 3.96zM14.34 14H9.66a14.4 14.4 0 0 1 0-4h4.68a14.4 14.4 0 0 1 0 4zm.25 5.56c.6-1.11 1.06-2.31 1.38-3.56h2.95a8.03 8.03 0 0 1-4.33 3.56zM16.36 14a16.5 16.5 0 0 0 0-4h3.38a8.1 8.1 0 0 1 0 4h-3.38z";
    public const string Info = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm1 15h-2v-6h2v6zm0-8h-2V7h2v2z";

    public const string Close = "M18.3 5.71L12 12.01 5.7 5.71 4.29 7.12 10.59 13.42 4.29 19.72 5.7 21.13 12 14.83 18.3 21.13 19.71 19.72 13.41 13.42 19.71 7.12z";
    public const string MiniPlayer = "M19 7h-8v6h8V7zm2-4H3a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h18a2 2 0 0 0 2-2V5a2 2 0 0 0-2-2zm0 16.01H3V4.98h18v14.03z";
    public const string Pin = "M16 9V4h1V2H7v2h1v5l-2 2v2h5.2v7h1.6v-7H18v-2l-2-2z";
    public const string Expand = "M10 21v-2H6.41l4.5-4.5-1.41-1.41-4.5 4.5V14H3v7h7zm4.5-10.09l4.5-4.5V10h2V3h-7v2h3.59l-4.5 4.5 1.41 1.41z";

    public static PathIcon Make(string data, double size = 18, IBrush? foreground = null) => new()
    {
        Data = StreamGeometry.Parse(data),
        Width = size,
        Height = size,
        Foreground = foreground ?? Brushes.White
    };
}
