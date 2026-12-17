using System;
using System.IO;
using System.Media;
using System.Text;

namespace Vors
{
    internal enum GameCue { Move, Reply, Win, Draw, Loss, Start, Finish }

    internal static class GameSounds
    {
        private static readonly SoundPlayer[] Players =
        {
            Chime(88, 392), Chime(88, 294), Chime(115, 294, 370, 440),
            Chime(110, 330, 370), Chime(135, 330, 247),
            Chime(105, 294, 392), Chime(135, 294, 440, 494)
        };

        internal static void Play(GameCue cue)
        {
            try { Players[(int)cue].Play(); }
            catch (InvalidOperationException) { }
            catch (TimeoutException) { }
        }

        // Mono 16-bit PCM. Fade in and out at zero slope to avoid clicks between notes.
        private static SoundPlayer Chime(int milliseconds, params int[] notes)
        {
            const int rate = 22050;
            int samples = rate * milliseconds / 1000;
            int bytes = samples * notes.Length * 2;
            var stream = new MemoryStream(44 + bytes);
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, true))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + bytes);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(rate);
                writer.Write(rate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(bytes);
                foreach (int frequency in notes)
                    for (int i = 0; i < samples; i++)
                    {
                        double phase = 2 * Math.PI * frequency * i / rate;
                        double t = (double)i / (samples - 1);
                        double envelope = Math.Sin(Math.PI * (t < 0.18 ? t / 0.36 : (1 - t) / 1.64));
                        double volume = 2200 * envelope * envelope;
                        writer.Write((short)(volume * (Math.Sin(phase) + 0.045 * Math.Sin(2 * phase))));
                    }
            }
            stream.Position = 0;
            return new SoundPlayer(stream);
        }
    }
}
