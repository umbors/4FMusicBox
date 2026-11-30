namespace LolVoice;

internal readonly record struct MixLevels(double MicrophonePower, double SoundPower)
{
    internal const double SilenceFloor = 1e-9;

    internal bool IsSilent => MicrophonePower < SilenceFloor && SoundPower < SilenceFloor;

    internal int MicrophonePercent
    {
        get
        {
            double mic = MicrophonePower < SilenceFloor ? 0 : MicrophonePower;
            double sound = SoundPower < SilenceFloor ? 0 : SoundPower;
            return mic + sound == 0 ? 0 : (int)Math.Round(100 * mic / (mic + sound));
        }
    }

    internal static string Decibels(double power) => power < SilenceFloor ? "−∞" : $"{10 * Math.Log10(power):0.0}";
}

internal sealed record MixTake(float[] Samples, MixLevels Levels);

internal sealed class MixRecording(int sampleCount)
{
    private readonly float[] samples = new float[sampleCount];
    private int position;
    private double microphoneEnergy;
    private double soundEnergy;

    internal int Progress => 100 * position / samples.Length;
    internal MixTake? Completed { get; private set; }

    internal void Append(ReadOnlySpan<float> mix, double micEnergy, double effectEnergy)
    {
        mix.CopyTo(samples.AsSpan(position));
        position += mix.Length;
        microphoneEnergy += micEnergy;
        soundEnergy += effectEnergy;
        if (position == samples.Length)
            Completed = new MixTake(samples, new MixLevels(microphoneEnergy / position, soundEnergy / position));
    }

    internal int Remaining => samples.Length - position;
}

internal readonly record struct MixPreviewState(MixLevels LiveLevels, int? Progress, MixTake? Recording, string? Error);
