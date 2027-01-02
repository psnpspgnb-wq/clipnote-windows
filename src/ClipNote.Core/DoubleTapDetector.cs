namespace ClipNote.Core;

/// <summary>Modifier key that can be double-tapped to open the popup
/// (Clibor / PowerToys Mouse Utilities style).</summary>
public enum DoubleTapModifier
{
    Ctrl,
    Shift,
    Alt,
}

/// <summary>
/// Pure state machine detecting a double-tap of a single modifier key:
/// the key is pressed and released alone (no other key in between, not a
/// long press) twice, with a short gap between the taps. Fed with raw
/// virtual-key codes and millisecond timestamps from a low-level keyboard
/// hook; contains no OS calls so it can be unit-tested.
/// </summary>
public sealed class DoubleTapDetector
{
    public const long DefaultMaxGapMs = 400;
    public const long DefaultMaxTapDurationMs = 350;

    private readonly DoubleTapModifier _modifier;
    private readonly long _maxGapMs;
    private readonly long _maxTapDurationMs;

    private long? _downAt;
    private bool _pressInvalidated;
    private long? _firstTapReleasedAt;

    public DoubleTapDetector(
        DoubleTapModifier modifier,
        long maxGapMs = DefaultMaxGapMs,
        long maxTapDurationMs = DefaultMaxTapDurationMs)
    {
        _modifier = modifier;
        _maxGapMs = maxGapMs;
        _maxTapDurationMs = maxTapDurationMs;
    }

    public void Reset()
    {
        _downAt = null;
        _pressInvalidated = false;
        _firstTapReleasedAt = null;
    }

    /// <summary>Returns true when this key-down completes nothing yet;
    /// detection fires on key-up. Kept symmetric with OnKeyUp.</summary>
    public bool OnKeyDown(int virtualKey, long timestampMs)
    {
        if (IsTargetKey(virtualKey))
        {
            // Ignore auto-repeat and the other side of the same modifier
            // while one side is already down.
            if (_downAt is null)
            {
                _downAt = timestampMs;
                _pressInvalidated = false;
            }
            return false;
        }

        // Any other key (including another modifier) breaks the sequence:
        // this press is a chord, not a tap, and a pending first tap is void.
        if (_downAt is not null) _pressInvalidated = true;
        _firstTapReleasedAt = null;
        return false;
    }

    /// <summary>Returns true exactly when a double-tap completes.</summary>
    public bool OnKeyUp(int virtualKey, long timestampMs)
    {
        if (!IsTargetKey(virtualKey)) return false;
        if (_downAt is not { } downAt) return false;
        _downAt = null;

        var duration = timestampMs - downAt;
        if (_pressInvalidated || duration < 0 || duration > _maxTapDurationMs)
        {
            // Chord or long press: not a tap, and it voids a pending first tap.
            _pressInvalidated = false;
            _firstTapReleasedAt = null;
            return false;
        }
        _pressInvalidated = false;

        if (_firstTapReleasedAt is { } firstReleased &&
            downAt - firstReleased <= _maxGapMs &&
            downAt >= firstReleased)
        {
            _firstTapReleasedAt = null;
            return true;
        }

        _firstTapReleasedAt = timestampMs;
        return false;
    }

    private bool IsTargetKey(int vk) => _modifier switch
    {
        // Generic, left and right variants of each modifier.
        DoubleTapModifier.Ctrl => vk is 0x11 or 0xA2 or 0xA3,
        DoubleTapModifier.Shift => vk is 0x10 or 0xA0 or 0xA1,
        DoubleTapModifier.Alt => vk is 0x12 or 0xA4 or 0xA5,
        _ => false,
    };
}
