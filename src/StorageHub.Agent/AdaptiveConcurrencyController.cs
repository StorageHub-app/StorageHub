namespace StorageHub.Agent;

/// <summary>
/// Tunes how many jobs run at once from what the workers achieve together. It starts at the
/// configured floor, ramps after sustained healthy windows, and backs off on errors or a material
/// regression. Its bounds can change while it runs: see <see cref="Reconfigure"/>.
/// </summary>
/// <remarks>
/// <para>
/// It judges a window of completions, not each job on its own. Judging per job made it hold itself
/// at the floor: a small file is mostly request overhead, so its bytes per second look tiny beside
/// a large one's and read as a regression; and every step up shares the link between more jobs, so
/// each job looks slower and the step is taken back. Aggregate throughput rises with concurrency
/// whenever concurrency is actually helping, which is the question being asked.
/// </para>
/// <para>
/// Bytes and files are both measured. A run of small files moves few bytes but many files, and a
/// window counts as healthy when either holds up; only both falling is a regression.
/// </para>
/// </remarks>
public sealed class AdaptiveConcurrencyController
{
    /// <summary>The most jobs any controller allows: the transfer queue's manual override ceiling.</summary>
    public const int AbsoluteMaximum = 64;

    /// <summary>How long a measuring window lasts before it is judged.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    private const double HealthyRatio = 0.85;
    private const double RegressionRatio = 0.60;
    private const int HealthyWindowsPerStep = 2;

    private readonly object _gate = new();
    private readonly TimeProvider _timeProvider;
    private bool _enabled;
    private int _minimum;
    private int _maximum;
    private int _current;
    private int _healthyStreak;
    private double _bytesEwma;
    private double _filesEwma;
    private long _windowStartedAt;
    private long _windowBytes;
    private int _windowFiles;

    public AdaptiveConcurrencyController(bool enabled, int minimum, int maximum, TimeProvider? timeProvider = null)
    {
        Validate(minimum, maximum);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _enabled = enabled;
        _minimum = minimum;
        _maximum = maximum;
        _current = enabled ? minimum : maximum;
        _windowStartedAt = _timeProvider.GetTimestamp();
    }

    public int CurrentLimit => Volatile.Read(ref _current);

    public int MaximumLimit => Volatile.Read(ref _maximum);

    public bool Enabled
    {
        get
        {
            lock (_gate)
            {
                return _enabled;
            }
        }
    }

    /// <summary>
    /// Takes new bounds without disturbing anything running: the limit only decides whether the next
    /// job may start. Still adaptive, it keeps its place, moved inside the new bounds; switched to
    /// adaptive, it starts at the floor as it would have at startup; switched off, it runs at the
    /// ceiling.
    /// </summary>
    public void Reconfigure(bool enabled, int minimum, int maximum)
    {
        Validate(minimum, maximum);
        lock (_gate)
        {
            var current = enabled
                ? _enabled ? Math.Clamp(_current, minimum, maximum) : minimum
                : maximum;
            _enabled = enabled;
            _minimum = minimum;
            _maximum = maximum;
            Volatile.Write(ref _current, current);
            ResetMeasurement();
        }
    }

    /// <summary>A job finished; <paramref name="bytes"/> is what it moved, zero when unknown.</summary>
    public void ReportSuccess(long bytes)
    {
        lock (_gate)
        {
            if (!_enabled)
            {
                return;
            }

            _windowBytes += Math.Max(0, bytes);
            _windowFiles++;
            var elapsed = _timeProvider.GetElapsedTime(_windowStartedAt);
            if (elapsed < Window)
            {
                return;
            }

            Judge(_windowBytes / elapsed.TotalSeconds, _windowFiles / elapsed.TotalSeconds);
            _windowStartedAt = _timeProvider.GetTimestamp();
            _windowBytes = 0;
            _windowFiles = 0;
        }
    }

    public void ReportFailure()
    {
        lock (_gate)
        {
            if (!_enabled)
            {
                return;
            }

            Volatile.Write(ref _current, Math.Max(_minimum, _current - 1));
            _healthyStreak = 0;
        }
    }

    private void Judge(double bytesPerSecond, double filesPerSecond)
    {
        var priorBytes = _bytesEwma;
        var priorFiles = _filesEwma;
        _bytesEwma = priorBytes == 0 ? bytesPerSecond : (priorBytes * 0.75) + (bytesPerSecond * 0.25);
        _filesEwma = priorFiles == 0 ? filesPerSecond : (priorFiles * 0.75) + (filesPerSecond * 0.25);

        // Steps are a quarter of where it stands, at least one, so 4 to 16 takes a few windows
        // rather than twelve, and a fall from 32 sheds load as fast as it was taken on.
        var step = Math.Max(1, _current / 4);
        if (priorFiles > 0 &&
            bytesPerSecond < priorBytes * RegressionRatio &&
            filesPerSecond < priorFiles * RegressionRatio)
        {
            Volatile.Write(ref _current, Math.Max(_minimum, _current - step));
            _healthyStreak = 0;
            return;
        }

        if (priorFiles == 0 ||
            bytesPerSecond >= priorBytes * HealthyRatio ||
            filesPerSecond >= priorFiles * HealthyRatio)
        {
            if (++_healthyStreak >= HealthyWindowsPerStep && _current < _maximum)
            {
                Volatile.Write(ref _current, Math.Min(_maximum, _current + step));
                _healthyStreak = 0;
            }

            return;
        }

        _healthyStreak = 0;
    }

    private void ResetMeasurement()
    {
        _healthyStreak = 0;
        _bytesEwma = 0;
        _filesEwma = 0;
        _windowStartedAt = _timeProvider.GetTimestamp();
        _windowBytes = 0;
        _windowFiles = 0;
    }

    private static void Validate(int minimum, int maximum)
    {
        if (minimum < 1 || maximum < minimum || maximum > AbsoluteMaximum)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximum),
                $"Concurrency bounds must be ordered between 1 and {AbsoluteMaximum}.");
        }
    }
}
