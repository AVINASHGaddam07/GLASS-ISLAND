using System;
using System.Collections.Generic;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace GlassIsland
{
    internal sealed class AudioBeatDetector : IDisposable
    {
        const int FftSize = 1024;
        const int FftOrder = 10;
        const int FftHopSize = 256;
        readonly WasapiLoopbackCapture _capture;
        readonly float[] _monoSamples = new float[FftSize];
        readonly Complex[] _fftBuffer = new Complex[FftSize];
        readonly float[] _previousMagnitudes = new float[FftSize / 2];
        readonly Queue<float> _recentFlux = new Queue<float>();
        float _previousFlux;
        DateTime _lastBeatUtc = DateTime.MinValue;
        int _sampleWriteIndex;
        int _samplesSinceFft;
        bool _disposed;

        public AudioBeatDetector(MMDevice device = null)
        {
            if (device != null)
            {
                try
                {
                    _capture = new WasapiLoopbackCapture(device);
                }
                catch
                {
                    _capture = new WasapiLoopbackCapture();
                }
            }
            else
            {
                _capture = new WasapiLoopbackCapture();
            }
            _capture.DataAvailable += OnDataAvailable;
        }

        public event Action<float> BeatDetected;
        public event Action<float> AudioLevelAvailable;
        public event Action<float[]> SpectrumAvailable;
        public event Action<float[]> Spectrum20Available;

        static readonly double[] BandCutoffs7 = { 35, 110, 260, 600, 1500, 3500, 7500, 16000 };
        static readonly double[] BandCutoffs20 = {
            30, 60, 100, 160, 250, 380, 560, 800, 1150, 1600,
            2200, 3000, 4100, 5600, 7500, 9800, 12500, 15500, 18500, 21000, 24000
        };

        readonly float[] _spectrumBands7 = new float[7];
        readonly float[] _spectrumBands20 = new float[20];

        public void Start() => _capture.StartRecording();

        void OnDataAvailable(object sender, WaveInEventArgs args)
        {
            try
            {
                WaveFormat format = _capture.WaveFormat;
                int bytesPerSample = format.BitsPerSample / 8;
                if (bytesPerSample < 1 || args.BytesRecorded < bytesPerSample)
                    return;
                int frameSize = bytesPerSample * format.Channels;
                if (frameSize <= 0 || args.BytesRecorded < frameSize)
                    return;

                bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat;
                bool isPcm = format.Encoding == WaveFormatEncoding.Pcm;
                if (format is WaveFormatExtensible extensible)
                {
                    Guid subFormat = extensible.SubFormat;
                    isFloat |= subFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
                    isPcm |= subFormat == new Guid("00000001-0000-0010-8000-00aa00389b71");
                }

                double squareSum = 0;
                int sampleCount = 0;
                for (int offset = 0; offset + frameSize <= args.BytesRecorded; offset += frameSize)
                {
                    float monoSample = 0;
                    for (int channel = 0; channel < format.Channels; channel++)
                    {
                        int sampleOffset = offset + channel * bytesPerSample;
                        float sample;
                        if (isFloat && bytesPerSample == 4)
                        {
                            sample = BitConverter.ToSingle(args.Buffer, sampleOffset);
                        }
                        else if (isPcm)
                        {
                            switch (bytesPerSample)
                            {
                                case 1:
                                    sample = (args.Buffer[sampleOffset] - 128) / 128f;
                                    break;
                                case 2:
                                    sample = BitConverter.ToInt16(args.Buffer, sampleOffset) / 32768f;
                                    break;
                                case 3:
                                    int value = args.Buffer[sampleOffset] |
                                                (args.Buffer[sampleOffset + 1] << 8) |
                                                (args.Buffer[sampleOffset + 2] << 16);
                                    if ((value & 0x800000) != 0)
                                        value |= unchecked((int)0xff000000);
                                    sample = value / 8388608f;
                                    break;
                                case 4:
                                    sample = BitConverter.ToInt32(args.Buffer, sampleOffset) / 2147483648f;
                                    break;
                                default:
                                    return;
                            }
                        }
                        else
                        {
                            return;
                        }

                        if (float.IsNaN(sample) || float.IsInfinity(sample))
                            sample = 0;
                        monoSample += sample;
                        squareSum += sample * sample;
                        sampleCount++;
                    }

                    monoSample /= format.Channels;
                    _monoSamples[_sampleWriteIndex] = monoSample;
                    _sampleWriteIndex = (_sampleWriteIndex + 1) % FftSize;
                    _samplesSinceFft++;
                    if (_samplesSinceFft >= FftHopSize)
                    {
                        _samplesSinceFft = 0;
                        AnalyzeSpectrumAndOnset(format.SampleRate);
                    }
                }

                if (sampleCount == 0)
                    return;

                float level = (float)Math.Sqrt(squareSum / sampleCount);
                if (float.IsNaN(level) || float.IsInfinity(level))
                    return;

                float normalizedLevel = (float)(Math.Log10(1 + level * 80) / Math.Log10(1 + 0.35 * 80));
                AudioLevelAvailable?.Invoke(Math.Clamp(normalizedLevel, 0f, 1f));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Analyzing playback audio for beats failed: {ex}");
            }
        }

        void AnalyzeSpectrumAndOnset(int sampleRate)
        {
            double windowSum = 0;
            for (int i = 0; i < FftSize; i++)
            {
                int sampleIndex = (_sampleWriteIndex + i) % FftSize;
                double hann = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));
                _fftBuffer[i].X = (float)(_monoSamples[sampleIndex] * hann);
                _fftBuffer[i].Y = 0;
                windowSum += hann;
            }

            if (windowSum <= 0.0001) return;

            FastFourierTransform.FFT(true, FftOrder, _fftBuffer);

            double hzPerBin = (double)sampleRate / FftSize;
            int halfFft = FftSize / 2;
            var currentMagnitudes = new float[halfFft];
            for (int bin = 0; bin < halfFft; bin++)
            {
                currentMagnitudes[bin] = (float)(Math.Sqrt(
                    _fftBuffer[bin].X * _fftBuffer[bin].X +
                    _fftBuffer[bin].Y * _fftBuffer[bin].Y) / windowSum);
            }

            // 1. Compute 7-band frequency spectrum for compact waveform bars
            for (int k = 0; k < 7; k++)
            {
                int bStart = Math.Max(1, (int)(BandCutoffs7[k] / hzPerBin));
                int bEnd = Math.Min(halfFft - 1, (int)(BandCutoffs7[k + 1] / hzPerBin));
                if (bEnd <= bStart) bEnd = bStart + 1;

                double bandMagSum = 0;
                int bandCount = 0;
                for (int b = bStart; b < bEnd; b++)
                {
                    bandMagSum += currentMagnitudes[b];
                    bandCount++;
                }

                float avgMag = bandCount > 0 ? (float)(bandMagSum / bandCount) : 0f;
                float weight = 1.0f + k * 0.45f;
                float norm = (float)(Math.Log10(1 + avgMag * 460f * weight) / Math.Log10(1 + 16f));
                _spectrumBands7[k] = Math.Clamp(norm, 0f, 1f);
            }
            SpectrumAvailable?.Invoke((float[])_spectrumBands7.Clone());

            // 2. Compute 20-band frequency spectrum for expanded seekbar equalizer
            for (int k = 0; k < 20; k++)
            {
                int bStart = Math.Max(1, (int)(BandCutoffs20[k] / hzPerBin));
                int bEnd = Math.Min(halfFft - 1, (int)(BandCutoffs20[k + 1] / hzPerBin));
                if (bEnd <= bStart) bEnd = bStart + 1;

                double bandMagSum = 0;
                int bandCount = 0;
                for (int b = bStart; b < bEnd; b++)
                {
                    bandMagSum += currentMagnitudes[b];
                    bandCount++;
                }

                float avgMag = bandCount > 0 ? (float)(bandMagSum / bandCount) : 0f;
                float weight = 1.0f + (float)Math.Pow(k * 0.16f, 1.30f);
                float norm = (float)(Math.Log10(1 + avgMag * 420f * weight) / Math.Log10(1 + 15f));
                _spectrumBands20[k] = Math.Clamp(norm, 0f, 1f);
            }
            Spectrum20Available?.Invoke((float[])_spectrumBands20.Clone());

            // 3. Transient Onset Beat Detection (Bass kicks + Snare/Percussion flux)
            float bassFlux = 0;
            int bassStart = Math.Max(1, (int)Math.Ceiling(30d * FftSize / sampleRate));
            int bassEnd = Math.Min(halfFft - 1, (int)Math.Floor(170d * FftSize / sampleRate));
            for (int bin = bassStart; bin <= bassEnd; bin++)
            {
                float diff = currentMagnitudes[bin] - _previousMagnitudes[bin];
                if (diff > 0)
                    bassFlux += diff;
            }

            float midFlux = 0;
            int midStart = bassEnd + 1;
            int midEnd = Math.Min(halfFft - 1, (int)Math.Floor(2200d * FftSize / sampleRate));
            for (int bin = midStart; bin <= midEnd; bin++)
            {
                float diff = currentMagnitudes[bin] - _previousMagnitudes[bin];
                if (diff > 0)
                    midFlux += diff;
            }

            Array.Copy(currentMagnitudes, _previousMagnitudes, halfFft);

            float totalFlux = bassFlux * 2.2f + midFlux * 0.40f;

            _recentFlux.Enqueue(totalFlux);
            while (_recentFlux.Count > 32)
                _recentFlux.Dequeue();

            float averageFlux = 0;
            foreach (float recent in _recentFlux)
                averageFlux += recent;
            averageFlux /= _recentFlux.Count;

            // Highly responsive adaptive threshold: accurately tracks beats across quiet and loud playback
            float dynamicThreshold = Math.Max(0.00015f, averageFlux * 1.18f);
            DateTime now = DateTime.UtcNow;
            bool isDebounced = (now - _lastBeatUtc).TotalMilliseconds >= 115;

            bool onset = _recentFlux.Count >= 5 &&
                         totalFlux > dynamicThreshold &&
                         totalFlux >= _previousFlux &&
                         isDebounced;

            if (onset)
            {
                float excess = totalFlux - dynamicThreshold;
                float strength = Math.Clamp(excess / Math.Max(dynamicThreshold * 0.9f, 0.0003f), 0.30f, 1.0f);
                _lastBeatUtc = now;
                BeatDetected?.Invoke(strength);
            }

            _previousFlux = totalFlux;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _capture.DataAvailable -= OnDataAvailable;
            try
            {
                _capture.StopRecording();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Stopping audio beat capture failed: {ex}");
            }
            finally
            {
                _capture.Dispose();
            }
        }
    }
}
