using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Vors
{
    internal sealed class WebcamAudioLevel
    {
        private const string PeakKey = "lavfi.astats.Overall.Peak_level";
        public const string Filter = "astats=metadata=1:reset=1:measure_perchannel=none:measure_overall=Peak_level," +
            "ametadata=mode=print:key=" + PeakKey + @":file='pipe\:2':direct=1";

        private readonly object gate = new object();
        private double peak = Double.NegativeInfinity;
        private bool updated;

        public bool ReadLog(string line)
        {
            if (line.StartsWith("frame:", StringComparison.Ordinal)) return true;
            if (!line.StartsWith(PeakKey + "=", StringComparison.Ordinal)) return false;
            string value = line.Substring(PeakKey.Length + 1);
            double level;
            if (value == "-inf") level = Double.NegativeInfinity;
            else if (!Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out level) || Double.IsNaN(level))
                return true;
            lock (gate)
            {
                peak = Math.Max(peak, Math.Min(0, level));
                updated = true;
            }
            return true;
        }

        public bool TakePeak(out double level)
        {
            lock (gate)
            {
                level = peak;
                bool available = updated;
                updated = false;
                peak = Double.NegativeInfinity;
                return available;
            }
        }
    }

    internal sealed class WebcamMicrophoneMonitor
    {
        private readonly Process process;
        private string error;
        public readonly WebcamAudioLevel Levels = new WebcamAudioLevel();
        public Task<string> Completion { get; private set; }

        public WebcamMicrophoneMonitor(string encoder, string[] input)
        {
            var args = input.Concat(new[] { "-map", "0:a:0", "-af", WebcamAudioLevel.Filter, "-f", "null", "-" });
            process = WebcamCapture.StartEncoder(encoder, args);
            process.ErrorDataReceived += (sender, e) =>
            {
                if (!String.IsNullOrWhiteSpace(e.Data) && !Levels.ReadLog(e.Data)) error = e.Data;
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            Completion = Task.Run(() =>
            {
                using (process)
                {
                    process.WaitForExit();
                    return error;
                }
            });
        }

        public async Task StopAsync()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            await Completion.ConfigureAwait(false);
        }
    }
}
