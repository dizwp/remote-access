using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace RemoteServer;

internal static class Program
{
    

    private const byte PacketFrame = 1;

    private const byte CmdMouseMove = 1;
    private const byte CmdMouseDown = 2;
    private const byte CmdMouseUp = 3;
    private const byte CmdMouseWheel = 4;
    private const byte CmdKeyDown = 5;
    private const byte CmdKeyUp = 6;
    private const byte CmdStreamSettings = 7;
    private const byte CmdPing = 8;

    private static readonly ImageCodecInfo? JpegCodec = ImageCodecInfo
        .GetImageEncoders()
        .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);

    [STAThread]
    private static void Main(){
        ApplicationConfiguration.Initialize();
        Application.Run(new Host());
    }

    internal static void HandleClientSession(TcpClient client, CancellationToken serverToken, Stream stream, bool control, Screen display)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        using var close = sessionCts.Token.Register(()=>client.Dispose());
        var settings = new StreamSettings { Control=control, Display=display };
        var commandThread = new Thread(() => ReceiveCommands(stream, settings, sessionCts))
        {
            IsBackground = true
        };
        commandThread.Start();

        SendVideoLoop(stream, settings, sessionCts);

        try { sessionCts.Cancel(); } catch(ObjectDisposedException) {}
        try { client.Close(); } catch { }
        commandThread.Join(500);
    }

    private static void SendVideoLoop(
        Stream stream,
        StreamSettings settings,
        CancellationTokenSource sessionCts)
    {
        Bitmap? frameBitmap = null;
        Graphics? frameGraphics = null;
        using var ms = new MemoryStream();
        using var encoderParams = new EncoderParameters(1);
        int lastQuality = -1;
        EncoderParameter? qualityParam = null;
        var frameHeader = new byte[5];
        var stopwatch = new Stopwatch();

        try
        {
            while (!sessionCts.IsCancellationRequested)
            {
                stopwatch.Restart();

                Rectangle bounds = settings.Bounds;
                if (frameBitmap == null || frameBitmap.Width != bounds.Width || frameBitmap.Height != bounds.Height)
                {
                    frameGraphics?.Dispose();
                    frameBitmap?.Dispose();
                    frameBitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
                    frameGraphics = Graphics.FromImage(frameBitmap);
                }

                try
                {
                    frameGraphics!.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                    NativeInput.DrawCursor(frameGraphics, bounds);
                }
                catch (Win32Exception)
                {
                    // Desktop temporarily unavailable (UAC prompt, lock screen, or non-interactive session)
                    frameGraphics!.Clear(Color.FromArgb(24, 26, 32));
                    TextRenderer.DrawText(
                        frameGraphics,
                        "Экран временно недоступен (UAC или блокировка рабочего стола)",
                        SystemFonts.MessageBoxFont,
                        new Rectangle(Point.Empty, bounds.Size),
                        Color.LightGray,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }

                ms.SetLength(0);
                int quality = settings.Quality;
                if (JpegCodec != null)
                {
                    if (quality != lastQuality)
                    {
                        qualityParam?.Dispose();
                        qualityParam = new EncoderParameter(Encoder.Quality, (long)quality);
                        encoderParams.Param[0] = qualityParam;
                        lastQuality = quality;
                    }
                    frameBitmap.Save(ms, JpegCodec, encoderParams);
                }
                else
                {
                    frameBitmap.Save(ms, ImageFormat.Jpeg);
                }

                int length = (int)ms.Length;
                frameHeader[0] = PacketFrame;
                BitConverter.TryWriteBytes(frameHeader.AsSpan(1, 4), length);

                var stamp=Interlocked.Exchange(ref settings.Ping,0);
                if(stamp!=0){
                    byte[] response=[8,8,0,0,0,..BitConverter.GetBytes(stamp)];
                    stream.Write(response);
                }
                stream.Write(frameHeader, 0, 5);
                stream.Write(ms.GetBuffer(), 0, length);

                int targetFrameMs = 1000 / Math.Clamp(settings.TargetFps, 1, 60);
                int elapsedMs = (int)stopwatch.ElapsedMilliseconds;
                int sleepMs = targetFrameMs - elapsedMs;
                if (sleepMs > 1)
                {
                    Thread.Sleep(sleepMs);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Normal disconnect path
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Ошибка отправки видео: {ex.Message}");
        }
        finally
        {
            qualityParam?.Dispose();
            frameGraphics?.Dispose();
            frameBitmap?.Dispose();
        }
    }

    private static void ReceiveCommands(
        Stream stream,
        StreamSettings settings,
        CancellationTokenSource sessionCts)
    {
        var commandBuffer = new byte[1];
        var payloadBuffer = new byte[12];

        try
        {
            while (!sessionCts.IsCancellationRequested)
            {
                int read = stream.Read(commandBuffer, 0, 1);
                if (read == 0) break;

                byte command = commandBuffer[0];
                if (!settings.Control && command is >= 1 and <= 6) return;
                Rectangle bounds = settings.Bounds;

                switch (command)
                {
                    case CmdMouseMove:
                        ReadExact(stream, payloadBuffer, 8);
                        NativeInput.MoveMouse(
                            BitConverter.ToInt32(payloadBuffer, 0),
                            BitConverter.ToInt32(payloadBuffer, 4),
                            bounds);
                        break;

                    case CmdMouseDown:
                        ReadExact(stream, payloadBuffer, 9);
                        NativeInput.MouseButton(
                            payloadBuffer[0],
                            isDown: true,
                            BitConverter.ToInt32(payloadBuffer, 1),
                            BitConverter.ToInt32(payloadBuffer, 5),
                            bounds);
                        break;

                    case CmdMouseUp:
                        ReadExact(stream, payloadBuffer, 9);
                        NativeInput.MouseButton(
                            payloadBuffer[0],
                            isDown: false,
                            BitConverter.ToInt32(payloadBuffer, 1),
                            BitConverter.ToInt32(payloadBuffer, 5),
                            bounds);
                        break;

                    case CmdMouseWheel:
                        ReadExact(stream, payloadBuffer, 12);
                        NativeInput.MouseWheel(
                            BitConverter.ToInt32(payloadBuffer, 0),
                            BitConverter.ToInt32(payloadBuffer, 4),
                            BitConverter.ToInt32(payloadBuffer, 8),
                            bounds);
                        break;

                    case CmdKeyDown:
                        ReadExact(stream, payloadBuffer, 4);
                        NativeInput.KeyEvent(BitConverter.ToInt32(payloadBuffer, 0), isUp: false);
                        break;

                    case CmdKeyUp:
                        ReadExact(stream, payloadBuffer, 4);
                        NativeInput.KeyEvent(BitConverter.ToInt32(payloadBuffer, 0), isUp: true);
                        break;

                    case CmdStreamSettings:
                        ReadExact(stream, payloadBuffer, 2);
                        settings.Quality = Math.Clamp((int)payloadBuffer[0], 10, 100);
                        settings.TargetFps = Math.Clamp((int)payloadBuffer[1], 1, 60);
                        break;

                    case CmdPing:
                        ReadExact(stream,payloadBuffer,8);
                        Interlocked.Exchange(ref settings.Ping, BitConverter.ToInt64(payloadBuffer));
                        break;

                    default:
                        return;
                }
            }
        }
        catch
        {
            // Disconnect or stream closed
        }
        finally
        {
            try { sessionCts.Cancel(); } catch(ObjectDisposedException) {}
        }
    }

    private static Rectangle GetPrimaryScreenBounds()
    {
        return Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
    }

    private static void ReadExact(Stream stream, byte[] buffer, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(buffer, offset, count - offset);
            if (read == 0) throw new IOException("Соединение разорвано");
            offset += read;
        }
    }

    private sealed class StreamSettings
    {
        public required Screen Display;
        public long Ping;
        public bool Control;
        public Rectangle Bounds {
            get {
                if (!Screen.AllScreens.Any(s=>s.DeviceName==Display.DeviceName && s.Bounds==Display.Bounds && s.Primary==Display.Primary))
                    throw new IOException("Конфигурация экрана изменилась");
                return Display.Bounds;
            }
        }
        public volatile int Quality = 75;
        public volatile int TargetFps = 20;
    }
}


