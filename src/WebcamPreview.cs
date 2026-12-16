using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Vors
{
    internal sealed class WebcamFrames
    {
        public const int Width = 480;
        public const int Height = 270;
        private const int Stride = Width * 3;
        private readonly object gate = new object();
        private byte[] latest = new byte[Stride * Height];
        private bool hasFrame, unread;

        public bool HasFrame { get { lock (gate) return hasFrame; } }

        public void Read(Stream stream)
        {
            byte[] next = new byte[latest.Length];
            int offset = 0;
            int count;
            while ((count = stream.Read(next, offset, next.Length - offset)) > 0)
            {
                offset += count;
                if (offset != next.Length) continue;
                lock (gate)
                {
                    var previous = latest;
                    latest = next;
                    next = previous;
                    hasFrame = unread = true;
                }
                offset = 0;
            }
        }

        public bool Paint(WriteableBitmap bitmap)
        {
            lock (gate)
            {
                if (!unread) return false;
                bitmap.WritePixels(new Int32Rect(0, 0, Width, Height), latest, Stride, 0);
                unread = false;
                return true;
            }
        }

        public static string[] OutputArguments()
        {
            string size = Width + ":" + Height;
            return new[] { "-map", "0:v:0", "-an", "-vf",
                "fps=12,scale=" + size + ":force_original_aspect_ratio=decrease,pad=" + size + ":(ow-iw)/2:(oh-ih)/2,setsar=1",
                "-pix_fmt", "bgr24", "-c:v", "rawvideo", "-threads", "1", "-f", "rawvideo", "pipe:1" };
        }
    }

    internal sealed class WebcamPreview
    {
        private readonly Process process;
        private string error;
        public readonly WebcamFrames Frames = new WebcamFrames();
        public Task<string> Completion { get; private set; }

        public WebcamPreview(string encoder, string[] arguments)
        {
            process = WebcamCapture.StartEncoder(encoder, arguments);
            process.ErrorDataReceived += (sender, e) =>
            {
                if (!String.IsNullOrWhiteSpace(e.Data)) error = e.Data;
            };
            process.BeginErrorReadLine();
            var output = process.StandardOutput.BaseStream;
            Completion = Task.Run(() =>
            {
                using (process)
                {
                    try { Frames.Read(output); }
                    catch (IOException failure)
                    {
                        error = failure.Message;
                        Kill();
                    }
                    process.WaitForExit();
                    return error;
                }
            });
        }

        public async Task StopAsync()
        {
            Kill();
            await Completion.ConfigureAwait(false);
        }

        private void Kill()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
        }
    }
}
