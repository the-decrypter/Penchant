using System;
using System.IO;
using System.Media;

namespace Penchant.Windows
{
    /// <summary>Short, soft beeps made on the spot.</summary>
    static class Beeper
    {
        static readonly object Gate = new object();
        static SoundPlayer player;
        static int madePitch, madeVolume;

        public static void Play(int pitch, int volume)
        {
            lock (Gate)
            {
                if (player == null || pitch != madePitch || volume != madeVolume)
                {
                    if (player != null) player.Dispose();
                    player = new SoundPlayer(Make(pitch, volume / 100.0));
                    player.Load();
                    madePitch = pitch; madeVolume = volume;
                }
                player.Play();      // returns at once
            }
        }

        internal static MemoryStream Make(int pitch, double volume)
        {
            const int rate = 22050, count = rate * 55 / 1000;
            var stream = new MemoryStream();
            var w = new BinaryWriter(stream);
            w.Write("RIFF".ToCharArray()); w.Write(36 + count * 2); w.Write("WAVEfmt ".ToCharArray());
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(count * 2);
            for (int i = 0; i < count; i++)
            {
                double fade = Math.Min(1, Math.Min(i, count - i) / (rate * 0.008));     // no clicks at either end
                w.Write((short)(Math.Sin(2 * Math.PI * pitch * i / rate) * fade * volume * 0.5 * short.MaxValue));
            }
            stream.Position = 0;
            return stream;
        }
    }
}
