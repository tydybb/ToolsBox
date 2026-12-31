namespace ToolsBox.Core.WorkCountdown;

/// <summary>
/// Moves an entire companion group horizontally inside its measured activity area.
/// Callers supply active elapsed time; hidden-window time is never accumulated here.
/// </summary>
public sealed class CountdownWanderMotion
{
    private const double MaximumTickSeconds = 0.25;
    private readonly double _pixelsPerSecond;
    private readonly double _pauseSeconds;
    private double _remainingPause;
    private bool _hasPosition;

    public CountdownWanderMotion(double pixelsPerSecond = 24, double pauseSeconds = 1.6)
    {
        if (!double.IsFinite(pixelsPerSecond) || pixelsPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pixelsPerSecond));
        }
        if (!double.IsFinite(pauseSeconds) || pauseSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pauseSeconds));
        }

        _pixelsPerSecond = pixelsPerSecond;
        _pauseSeconds = pauseSeconds;
        _remainingPause = pauseSeconds;
    }

    public double Position { get; private set; }
    public double MaximumX { get; private set; }
    public bool FacingRight { get; private set; } = true;
    public bool IsWalking { get; private set; }

    public void Resize(double areaWidth, double groupWidth)
    {
        MaximumX = double.IsFinite(areaWidth) && areaWidth >= 0 &&
            double.IsFinite(groupWidth) && groupWidth >= 0
            ? Math.Max(0, areaWidth - groupWidth)
            : 0;

        if (MaximumX == 0)
        {
            Position = 0;
            FacingRight = true;
            _hasPosition = false;
            Rest();
            return;
        }

        if (!_hasPosition)
        {
            Position = MaximumX / 2;
            FacingRight = true;
            _hasPosition = true;
            Rest();
        }
        else if (Position > MaximumX)
        {
            Position = MaximumX;
            FacingRight = false;
            Rest();
        }
    }

    public void Advance(TimeSpan elapsed)
    {
        if (MaximumX == 0 || elapsed <= TimeSpan.Zero)
        {
            return;
        }

        double seconds = Math.Min(elapsed.TotalSeconds, MaximumTickSeconds);
        if (!IsWalking)
        {
            double restingSeconds = Math.Min(_remainingPause, seconds);
            _remainingPause -= restingSeconds;
            seconds -= restingSeconds;
            if (_remainingPause > 0)
            {
                return;
            }
            IsWalking = true;
        }

        if (seconds == 0)
        {
            return;
        }

        double distance = _pixelsPerSecond * seconds;
        Position = FacingRight
            ? Math.Min(MaximumX, Position + distance)
            : Math.Max(0, Position - distance);

        if (Position == MaximumX)
        {
            FacingRight = false;
            Rest();
        }
        else if (Position == 0)
        {
            FacingRight = true;
            Rest();
        }
    }

    private void Rest()
    {
        IsWalking = false;
        _remainingPause = _pauseSeconds;
    }
}
