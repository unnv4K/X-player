using NAudio.Wave;

namespace XPlayer;

public sealed class EqualizerSampleProvider : ISampleProvider
{
    private readonly ISampleProvider source;
    private readonly PeakFilter[] filters;
    private float[] visualizerLevels = new float[24];

    public float[] GetVisualizerLevels() => Volatile.Read(ref visualizerLevels);
    private readonly float[] frequencies = [80f, 250f, 1000f, 4000f, 12000f];

    public EqualizerSampleProvider(ISampleProvider source)
    {
        this.source = source;
        filters = frequencies.Select(f => new PeakFilter(source.WaveFormat.SampleRate, source.WaveFormat.Channels, f, 0f)).ToArray();
    }

    public WaveFormat WaveFormat => source.WaveFormat;
    public bool Enabled { get; set; } = true;

    public void SetGain(int band, float gainDb)
    {
        if (band >= 0 && band < filters.Length)
            filters[band].SetGain(gainDb);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = source.Read(buffer, offset, count);
        if (read > 0) UpdateVisualizerLevels(buffer, offset, read);
        if (!Enabled) return read;
        int channels = WaveFormat.Channels;
        for (int n = 0; n < read; n++)
        {
            int channel = n % channels;
            float sample = buffer[offset + n];
            foreach (var filter in filters)
                sample = filter.Process(sample, channel);
            buffer[offset + n] = sample;
        }
        return read;
    }

    private void UpdateVisualizerLevels(float[] buffer, int offset, int count)
    {
        const int bands = 24;
        var previous = Volatile.Read(ref visualizerLevels);
        var next = new float[bands];
        for (int band = 0; band < bands; band++)
        {
            int start = offset + (int)((long)count * band / bands);
            int end = offset + (int)((long)count * (band + 1) / bands);
            double sum = 0;
            int samples = Math.Max(1, end - start);
            for (int i = start; i < end; i++) sum += buffer[i] * buffer[i];
            float rms = (float)Math.Sqrt(sum / samples);
            next[band] = Math.Clamp(previous[band] * 0.58f + rms * 0.42f, 0f, 1f);
        }
        Volatile.Write(ref visualizerLevels, next);
    }

    private sealed class PeakFilter
    {
        private readonly int channels;
        private readonly double frequency;
        private readonly double sampleRate;
        private readonly double q = 1.15;
        private double b0, b1, b2, a1, a2;
        private readonly double[] x1, x2, y1, y2;

        public PeakFilter(int sampleRate, int channels, double frequency, double gainDb)
        {
            this.channels = channels;
            this.frequency = Math.Min(frequency, sampleRate * 0.45);
            this.sampleRate = sampleRate;
            x1 = new double[channels]; x2 = new double[channels];
            y1 = new double[channels]; y2 = new double[channels];
            SetGain(gainDb);
        }

        public void SetGain(double gainDb)
        {
            double a = Math.Pow(10, gainDb / 40.0);
            double w0 = 2.0 * Math.PI * frequency / sampleRate;
            double alpha = Math.Sin(w0) / (2.0 * q);
            double cos = Math.Cos(w0);
            double aa0 = 1.0 + alpha / a;
            b0 = (1.0 + alpha * a) / aa0;
            b1 = (-2.0 * cos) / aa0;
            b2 = (1.0 - alpha * a) / aa0;
            a1 = (-2.0 * cos) / aa0;
            a2 = (1.0 - alpha / a) / aa0;
        }

        public float Process(float input, int channel)
        {
            double output = b0 * input + b1 * x1[channel] + b2 * x2[channel]
                            - a1 * y1[channel] - a2 * y2[channel];
            x2[channel] = x1[channel]; x1[channel] = input;
            y2[channel] = y1[channel]; y1[channel] = output;
            return (float)Math.Clamp(output, -1.0, 1.0);
        }
    }
}