using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Vors
{
    internal sealed class WebcamDevice
    {
        public readonly string Name;
        public readonly string Address;
        public readonly bool IsCamera;

        public WebcamDevice(string name, string address, bool isCamera)
        {
            Name = name;
            Address = address;
            IsCamera = isCamera;
        }

        public override string ToString() { return Name; }
    }

    internal static class WebcamCapture
    {
        private static readonly Regex DeviceLine = new Regex(@"\]\s+""(.*)"" \((video|audio|none)\)\s*$");
        private static readonly Regex AddressLine = new Regex(@"\]\s+Alternative name ""(.*)""\s*$");
        private const string AudioBufferMilliseconds = "100";

        public static string EncoderPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Vors", "tools", "ffmpeg.exe");
            }
        }

        public static string OutputFolder
        {
            get
            {
                string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (String.IsNullOrEmpty(videos))
                    videos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");
                return Path.Combine(videos, "Vors");
            }
        }

        public static WebcamDevice[] ReadDevices(string encoder)
        {
            var log = new StringBuilder();
            using (var process = StartEncoder(encoder, new[] { "-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy" }))
            {
                process.ErrorDataReceived += (sender, e) => { if (e.Data != null) log.AppendLine(e.Data); };
                process.BeginErrorReadLine();
                process.BeginOutputReadLine();
                if (!process.WaitForExit(10000))
                {
                    if (!process.HasExited) process.Kill();
                    throw new TimeoutException("Не удалось получить список устройств. Попробуйте обновить список.");
                }
                process.WaitForExit();
            }
            return ParseDevices(log.ToString());
        }

        internal static WebcamDevice[] ParseDevices(string text)
        {
            var devices = new List<WebcamDevice>();
            WebcamDevice pending = null;
            foreach (var line in text.Split('\n'))
            {
                var match = DeviceLine.Match(line);
                if (match.Success)
                {
                    if (pending != null) devices.Add(pending);
                    string name = match.Groups[1].Value;
                    string kind = match.Groups[2].Value;
                    pending = kind == "none" ? null : new WebcamDevice(name, name, kind == "video");
                }
                else if (pending != null)
                {
                    match = AddressLine.Match(line);
                    if (!match.Success) continue;
                    devices.Add(new WebcamDevice(pending.Name, match.Groups[1].Value, pending.IsCamera));
                    pending = null;
                }
            }
            if (pending != null) devices.Add(pending);
            return devices.GroupBy(device => new { device.IsCamera, device.Address }).Select(group => group.First()).ToArray();
        }

        public static WebcamRecording Start(WebcamDevice camera, WebcamDevice microphone)
        {
            string input = "video=" + camera.Address;
            bool audio = !String.IsNullOrEmpty(microphone.Address);
            if (audio) input += ":audio=" + microphone.Address;
            string path = Path.Combine(OutputFolder, "Vors-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + ".mp4");
            var inputArguments = new List<string> { "-f", "dshow", "-rtbufsize", "128M" };
            if (audio) inputArguments.AddRange(new[] { "-audio_buffer_size", AudioBufferMilliseconds });
            inputArguments.AddRange(new[] { "-i", input });
            return new WebcamRecording(EncoderPath, inputArguments.ToArray(), path, audio);
        }

        public static WebcamPreview StartPreview(WebcamDevice camera)
        {
            var input = new[] { "-hide_banner", "-loglevel", "error", "-f", "dshow", "-rtbufsize", "32M",
                "-i", "video=" + camera.Address };
            return new WebcamPreview(EncoderPath, input.Concat(WebcamFrames.OutputArguments()).ToArray());
        }

        public static WebcamMicrophoneMonitor MonitorMicrophone(WebcamDevice microphone)
        {
            var input = new[] { "-hide_banner", "-loglevel", "error", "-f", "dshow",
                "-audio_buffer_size", AudioBufferMilliseconds, "-i", "audio=" + microphone.Address };
            return new WebcamMicrophoneMonitor(EncoderPath, input);
        }

        internal static Process StartEncoder(string encoder, IEnumerable<string> arguments)
        {
            if (!File.Exists(encoder)) throw new FileNotFoundException("Компонент записи FFmpeg не найден.");
            var start = new ProcessStartInfo(encoder, String.Join(" ", arguments.Select(QuoteArgument)))
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8
            };
            return Process.Start(start);
        }

        private static string QuoteArgument(string value)
        {
            var quoted = new StringBuilder("\"");
            int slashes = 0;
            foreach (char character in value)
            {
                if (character == '\\')
                {
                    slashes++;
                    continue;
                }
                quoted.Append('\\', character == '"' ? slashes * 2 + 1 : slashes);
                quoted.Append(character);
                slashes = 0;
            }
            quoted.Append('\\', slashes * 2).Append('"');
            return quoted.ToString();
        }
    }

    internal sealed class WebcamResult
    {
        public readonly string FilePath;
        public readonly string Error;

        public WebcamResult(string filePath, string error)
        {
            FilePath = filePath;
            Error = error;
        }
    }

    internal sealed class WebcamRecording
    {
        private static readonly Regex ProgressLine = new Regex(@"^[a-z0-9_]+=");
        private readonly Process process;
        private readonly string destination;
        private readonly string partial;
        private readonly Queue<string> errors = new Queue<string>();
        private int frames;
        private int stopRequested;
        private int forcedStop;

        public Task<WebcamResult> Completion { get; private set; }
        public bool HasFrames { get { return Volatile.Read(ref frames) > 0; } }
        public readonly WebcamFrames Frames = new WebcamFrames();
        public readonly WebcamAudioLevel Levels;

        internal WebcamRecording(string encoder, string[] inputArguments, string destination, bool audio)
        {
            this.destination = destination;
            string folder = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(folder);
            partial = Path.Combine(folder, Path.GetFileNameWithoutExtension(destination) + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 8) + ".partial.mp4");
            var options = new List<string> { "-hide_banner", "-loglevel", "error", "-n", "-progress", "pipe:2", "-nostats" };
            options.AddRange(inputArguments);
            options.AddRange(new[] { "-map", "0:v:0", "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p" });
            if (audio)
            {
                Levels = new WebcamAudioLevel();
                options.AddRange(new[] { "-map", "0:a:0", "-af", WebcamAudioLevel.Filter, "-c:a", "aac", "-b:a", "128k" });
            }
            options.AddRange(new[] { "-movflags", "+faststart", partial });
            options.AddRange(WebcamFrames.OutputArguments());
            process = WebcamCapture.StartEncoder(encoder, options);
            process.ErrorDataReceived += ReadLog;
            process.BeginErrorReadLine();
            var output = process.StandardOutput.BaseStream;
            Completion = Task.Run(() => Finish(output));
        }

        public async Task StopAsync()
        {
            if (Interlocked.Exchange(ref stopRequested, 1) != 0) return;
            try
            {
                process.StandardInput.WriteLine("q");
                process.StandardInput.Flush();
            }
            catch (IOException) { }
            catch (InvalidOperationException) { }
            if (await Task.WhenAny(Completion, Task.Delay(15000)).ConfigureAwait(false) == Completion) return;
            Interlocked.Exchange(ref forcedStop, 1);
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
        }

        private void ReadLog(object sender, DataReceivedEventArgs e)
        {
            if (String.IsNullOrWhiteSpace(e.Data)) return;
            if (Levels != null && Levels.ReadLog(e.Data)) return;
            if (ProgressLine.IsMatch(e.Data))
            {
                int count;
                if (e.Data.StartsWith("frame=", StringComparison.Ordinal) && Int32.TryParse(e.Data.Substring(6), out count))
                    Interlocked.Exchange(ref frames, count);
                return;
            }
            if (errors.Count == 8) errors.Dequeue();
            errors.Enqueue(e.Data.Trim());
        }

        private WebcamResult Finish(Stream output)
        {
            using (process)
            {
                try { Frames.Read(output); }
                catch (IOException)
                {
                    try { if (!process.HasExited) process.Kill(); }
                    catch (InvalidOperationException) { }
                }
                process.WaitForExit();
                if (process.ExitCode == 0 && HasFrames && Volatile.Read(ref forcedStop) == 0)
                {
                    try
                    {
                        File.Move(partial, destination);
                        return new WebcamResult(destination, null);
                    }
                    catch (IOException error) { errors.Enqueue(error.Message); }
                    catch (UnauthorizedAccessException error) { errors.Enqueue(error.Message); }
                }
            }

            string details = errors.Count == 0 ? "" : Environment.NewLine + String.Join(Environment.NewLine, errors);
            if (File.Exists(partial) && new FileInfo(partial).Length > 0)
                details += Environment.NewLine + "Незавершённый файл: " + partial;
            return new WebcamResult(null, "Запись не завершена. Проверьте подключение и доступ к камере и микрофону." + details);
        }
    }
}
