namespace NightTray.UI;

/// <summary>Converts high-resolution wheel deltas to whole Windows wheel notches.</summary>
internal sealed class WheelDeltaAccumulator
{
    private const int WheelDelta = 120;
    private int _remainder;

    public int Accumulate(int delta)
    {
        if (delta == 0)
        {
            return 0;
        }

        if (Math.Sign(delta) != Math.Sign(_remainder))
        {
            Reset();
        }

        long total = (long)_remainder + delta;
        _remainder = (int)(total % WheelDelta);
        return (int)(total / WheelDelta);
    }

    public void Reset() => _remainder = 0;
}
