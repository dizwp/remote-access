using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RemoteClient;

internal sealed class RemoteScreenView : Control
{
    private Bitmap? _currentFrame;
    private string _placeholderText = "Нет подключения.\nУкажите IP и порт выше и нажмите «Подключиться».";

    public event Action? FullscreenToggleRequested;

    public Size RemoteResolution => _currentFrame?.Size ?? Size.Empty;

    public RemoteScreenView()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);

        TabStop = true;
        BackColor = Color.FromArgb(18, 18, 22);
        ForeColor = Color.FromArgb(180, 185, 195);
        Cursor = Cursors.Default;
    }

    public void SetFrame(Bitmap frame)
    {
        var old = _currentFrame;
        _currentFrame = frame;
        old?.Dispose();
        Invalidate();
    }

    public void ClearFrame(string placeholderText)
    {
        _placeholderText = placeholderText;
        var old = _currentFrame;
        _currentFrame = null;
        old?.Dispose();
        Invalidate();
    }

    public bool TryMapToRemote(Point clientPoint, out int remoteX, out int remoteY)
    {
        if (_currentFrame == null)
        {
            remoteX = 0;
            remoteY = 0;
            return false;
        }

        RectangleF drawRect = GetImageDrawRect(ClientSize, _currentFrame.Size);
        if (drawRect.Width <= 0 || drawRect.Height <= 0)
        {
            remoteX = 0;
            remoteY = 0;
            return false;
        }

        double normX = (clientPoint.X - drawRect.X) / drawRect.Width;
        double normY = (clientPoint.Y - drawRect.Y) / drawRect.Height;

        remoteX = Math.Clamp((int)Math.Round(normX * (_currentFrame.Width - 1)), 0, Math.Max(0, _currentFrame.Width - 1));
        remoteY = Math.Clamp((int)Math.Round(normY * (_currentFrame.Height - 1)), 0, Math.Max(0, _currentFrame.Height - 1));
        return true;
    }

    protected override bool IsInputKey(Keys keyData) => true;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.KeyCode) == Keys.F11)
        {
            FullscreenToggleRequested?.Invoke();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        if (_currentFrame == null)
        {
            TextRenderer.DrawText(
                e.Graphics,
                _placeholderText,
                Font,
                ClientRectangle,
                ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        RectangleF drawRect = GetImageDrawRect(ClientSize, _currentFrame.Size);
        e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(_currentFrame, drawRect);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _currentFrame?.Dispose();
            _currentFrame = null;
        }
        base.Dispose(disposing);
    }

    private static RectangleF GetImageDrawRect(Size viewport, Size imageSize)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0 || imageSize.Width <= 0 || imageSize.Height <= 0)
        {
            return RectangleF.Empty;
        }

        float scale = Math.Min(
            (float)viewport.Width / imageSize.Width,
            (float)viewport.Height / imageSize.Height);

        float drawWidth = imageSize.Width * scale;
        float drawHeight = imageSize.Height * scale;
        float offsetX = (viewport.Width - drawWidth) / 2f;
        float offsetY = (viewport.Height - drawHeight) / 2f;

        return new RectangleF(offsetX, offsetY, drawWidth, drawHeight);
    }
}
