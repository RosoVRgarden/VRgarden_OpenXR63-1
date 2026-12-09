using System;
using System.IO;
using UnityEngine;

/// <summary>
/// Loudness measuring and normalising of .wav files, for the Sound Browser.
/// Loudness follows ITU-R BS.1770 / EBU R128 (LUFS): K-weighting filter (how the ear hears), mean square in
/// 400 ms blocks (75 % overlap), absolute gate at -70 LUFS and relative gate 10 LU below, so silences don't count.
/// Normalising changes the gain to reach a target loudness, without letting the peak go above -1 dBFS.
/// Reads and writes PCM 8/16/24/32-bit and 32-bit float WAV.
/// </summary>
public static class WavLoudness
{
    public class Audio
    {
        public int channels, sampleRate, bits;
        public bool isFloat;
        public float[] samples;   // interleaved, -1..1
        public int Frames => samples.Length / Math.Max(1, channels);
    }

    // ------------------------------------------------------------------ measure

    /// <summary>Integrated loudness in LUFS (-inf for silence) and sample peak in dBFS.</summary>
    public static void Measure(Audio a, out double lufs, out double peakDb)
    {
        float peak = 0f;
        foreach (var s in a.samples) peak = Math.Max(peak, Math.Abs(s));
        peakDb = peak > 0 ? 20 * Math.Log10(peak) : double.NegativeInfinity;

        int ch = a.channels, frames = a.Frames, fs = a.sampleRate;
        // K-weighting: a high shelf (+4 dB above ~1.7 kHz) then a high pass (~38 Hz), coefficients for any sample rate.
        var filtered = new double[ch][];
        for (int c = 0; c < ch; c++)
        {
            var x = new double[frames];
            for (int i = 0; i < frames; i++) x[i] = a.samples[i * ch + c];
            Shelf(fs, out var b, out var aa); Biquad(x, b, aa);
            HighPass(fs, out b, out aa); Biquad(x, b, aa);
            filtered[c] = x;
        }

        int block = Math.Max(1, (int)(0.4 * fs)), step = Math.Max(1, block / 4);
        var z = new System.Collections.Generic.List<double>();       // mean square of each block, channels summed
        if (frames <= block) z.Add(BlockPower(filtered, 0, frames));
        else for (int start = 0; start + block <= frames; start += step) z.Add(BlockPower(filtered, start, block));

        Func<double, double> L = p => p > 0 ? -0.691 + 10 * Math.Log10(p) : double.NegativeInfinity;
        double sum = 0; int n = 0;
        foreach (var p in z) if (L(p) > -70) { sum += p; n++; }                  // absolute gate
        if (n == 0) { lufs = double.NegativeInfinity; return; }
        double relGate = L(sum / n) - 10;
        sum = 0; n = 0;
        foreach (var p in z) if (L(p) > -70 && L(p) > relGate) { sum += p; n++; } // relative gate
        lufs = n > 0 ? L(sum / n) : double.NegativeInfinity;
    }

    static double BlockPower(double[][] ch, int start, int len)
    {
        double total = 0;
        foreach (var x in ch)
        {
            double s = 0;
            for (int i = start; i < start + len; i++) s += x[i] * x[i];
            total += s / len;                    // channel weight 1 (front channels)
        }
        return total;
    }

    static void Shelf(int fs, out double[] b, out double[] a)
    {
        double f0 = 1681.974450955533, G = 3.999843853973347, Q = 0.7071752369554196;
        double K = Math.Tan(Math.PI * f0 / fs), Vh = Math.Pow(10, G / 20), Vb = Math.Pow(Vh, 0.4996667741545416);
        double a0 = 1 + K / Q + K * K;
        b = new[] { (Vh + Vb * K / Q + K * K) / a0, 2 * (K * K - Vh) / a0, (Vh - Vb * K / Q + K * K) / a0 };
        a = new[] { 1.0, 2 * (K * K - 1) / a0, (1 - K / Q + K * K) / a0 };
    }

    static void HighPass(int fs, out double[] b, out double[] a)
    {
        double f0 = 38.13547087602444, Q = 0.5003270373238773;
        double K = Math.Tan(Math.PI * f0 / fs), a0 = 1 + K / Q + K * K;
        b = new[] { 1.0, -2.0, 1.0 };
        a = new[] { 1.0, 2 * (K * K - 1) / a0, (1 - K / Q + K * K) / a0 };
    }

    static void Biquad(double[] x, double[] b, double[] a)
    {
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double y = b[0] * x[i] + b[1] * x1 + b[2] * x2 - a[1] * y1 - a[2] * y2;
            x2 = x1; x1 = x[i]; y2 = y1; y1 = y;
            x[i] = y;
        }
    }

    /// <summary>The gain (dB) that brings the sound to the target loudness, held back so the peak stays at or below the ceiling.</summary>
    public static double GainFor(double lufs, double peakDb, double targetLufs, double ceilingDb, out bool limitedByPeak)
    {
        double gain = targetLufs - lufs, room = ceilingDb - peakDb;
        limitedByPeak = gain > room;
        return Math.Min(gain, room);
    }

    public static void ApplyGain(Audio a, double db)
    {
        float k = (float)Math.Pow(10, db / 20);
        for (int i = 0; i < a.samples.Length; i++) a.samples[i] *= k;
    }

    // ------------------------------------------------------------------ WAV in / out

    public static Audio Read(string path)
    {
        using (var r = new BinaryReader(File.OpenRead(path)))
        {
            if (Id(r) != "RIFF") throw new Exception("not a WAV file");
            r.ReadInt32();
            if (Id(r) != "WAVE") throw new Exception("not a WAV file");
            var a = new Audio();
            int format = 0, blockAlign = 0;
            byte[] data = null;
            while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
            {
                string id = Id(r);
                int size = r.ReadInt32();
                long next = r.BaseStream.Position + size + (size & 1);
                if (id == "fmt ")
                {
                    format = r.ReadUInt16(); a.channels = r.ReadUInt16(); a.sampleRate = r.ReadInt32(); r.ReadInt32();
                    blockAlign = r.ReadUInt16(); a.bits = r.ReadUInt16();
                    if (format == 0xFFFE && size >= 40) { r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32(); format = r.ReadUInt16(); }   // extensible: real format
                }
                else if (id == "data") data = r.ReadBytes(Math.Min(size, (int)(r.BaseStream.Length - r.BaseStream.Position)));
                r.BaseStream.Position = Math.Min(next, r.BaseStream.Length);
            }
            if (data == null || a.channels == 0) throw new Exception("no sound data");
            a.isFloat = format == 3;
            if (format != 1 && format != 3) throw new Exception("compressed WAV (format " + format + ") is not supported");
            if (a.isFloat && a.bits != 32) throw new Exception(a.bits + "-bit float WAV is not supported");
            int bytes = a.bits / 8, count = data.Length / bytes;
            a.samples = new float[count];
            for (int i = 0, o = 0; i < count; i++, o += bytes)
            {
                switch (a.isFloat ? 32 + 100 : a.bits)
                {
                    case 132: a.samples[i] = BitConverter.ToSingle(data, o); break;
                    case 8: a.samples[i] = (data[o] - 128) / 128f; break;
                    case 16: a.samples[i] = BitConverter.ToInt16(data, o) / 32768f; break;
                    case 24: a.samples[i] = ((data[o] | data[o + 1] << 8 | (sbyte)data[o + 2] << 16)) / 8388608f; break;
                    case 32: a.samples[i] = BitConverter.ToInt32(data, o) / 2147483648f; break;
                    default: throw new Exception(a.bits + "-bit WAV is not supported");
                }
            }
            return a;
        }
    }

    public static void Write(string path, Audio a)
    {
        int bytes = a.bits / 8, dataSize = a.samples.Length * bytes;
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + dataSize); w.Write(new[] { 'W', 'A', 'V', 'E' });
            w.Write(new[] { 'f', 'm', 't', ' ' }); w.Write(16);
            w.Write((ushort)(a.isFloat ? 3 : 1)); w.Write((ushort)a.channels); w.Write(a.sampleRate);
            w.Write(a.sampleRate * a.channels * bytes); w.Write((ushort)(a.channels * bytes)); w.Write((ushort)a.bits);
            w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(dataSize);
            foreach (var f in a.samples)
            {
                float s = Mathf.Clamp(f, -1f, 1f);
                if (a.isFloat) { w.Write(s); continue; }
                switch (a.bits)
                {
                    case 8: w.Write((byte)Mathf.Clamp(Mathf.RoundToInt(s * 127f) + 128, 0, 255)); break;
                    case 16: w.Write((short)Mathf.Clamp(Mathf.RoundToInt(s * 32767f), -32768, 32767)); break;
                    case 24: int v = Mathf.Clamp(Mathf.RoundToInt(s * 8388607f), -8388608, 8388607); w.Write((byte)v); w.Write((byte)(v >> 8)); w.Write((byte)(v >> 16)); break;
                    case 32: w.Write((int)Math.Max(int.MinValue, Math.Min(int.MaxValue, Math.Round(s * 2147483647.0)))); break;
                }
            }
            if ((dataSize & 1) == 1) w.Write((byte)0);
        }
    }

    static string Id(BinaryReader r) => System.Text.Encoding.ASCII.GetString(r.ReadBytes(4));
}
