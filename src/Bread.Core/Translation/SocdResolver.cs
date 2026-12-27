namespace Bread.Core.Translation;

using Bread.Core.Domain;
using Bread.Core.Preset;

/// <summary>
/// Independent SOCD (simultaneous opposing cardinal direction) resolver.
/// </summary>
/// <remarks>
/// Pure, dependency-free evaluation: given the active keys on each side of an axis
/// (or D-pad dimension) and a press-order lookup, it returns the resolved direction.
/// No gamepad, preset, or device coupling — independently testable.
/// </remarks>
public sealed class SocdResolver
{
    /// <summary>
    /// Resolves the net direction for one opposing pair of keys.
    /// </summary>
    /// <returns>
    /// <c>-1</c> when the negative side wins, <c>1</c> when the positive side wins,
    /// <c>0</c> when neutral (no keys, or both sides active under <see cref="SocdMode.Neutral"/>).
    /// </returns>
    public int Resolve(
        SocdMode mode,
        IReadOnlyList<InputKey> negativeActive,
        IReadOnlyList<InputKey> positiveActive,
        Func<InputKey, long> getPressOrder)
    {
        ArgumentNullException.ThrowIfNull(negativeActive);
        ArgumentNullException.ThrowIfNull(positiveActive);
        ArgumentNullException.ThrowIfNull(getPressOrder);

        var negativeCount = negativeActive.Count;
        var positiveCount = positiveActive.Count;

        if (negativeCount == 0 && positiveCount == 0)
        {
            return 0;
        }

        if (negativeCount == 0)
        {
            return 1;
        }

        if (positiveCount == 0)
        {
            return -1;
        }

        if (mode == SocdMode.Neutral)
        {
            return 0;
        }

        var negativeOrder = negativeActive.Select(getPressOrder).ToList();
        var positiveOrder = positiveActive.Select(getPressOrder).ToList();

        if (mode == SocdMode.FirstInputWins)
        {
            return negativeOrder.Min() <= positiveOrder.Min() ? -1 : 1;
        }

        // LastInputWins (and any future mode that resolves by recency).
        return negativeOrder.Max() >= positiveOrder.Max() ? -1 : 1;
    }

    /// <summary>
    /// Resolves the target axis position for one opposing axis pair.
    /// </summary>
    public short ResolveAxis(
        SocdMode mode,
        IReadOnlyList<InputKey> minActive,
        IReadOnlyList<InputKey> maxActive,
        Func<InputKey, long> getPressOrder)
    {
        var direction = Resolve(mode, minActive, maxActive, getPressOrder);
        return direction switch
        {
            < 0 => (short)XboxAxisPosition.Min,
            > 0 => (short)XboxAxisPosition.Max,
            _ => (short)XboxAxisPosition.Center,
        };
    }

    /// <summary>
    /// Resolves the combined D-pad state from four opposing-direction key sets.
    /// </summary>
    public int ResolveDpad(
        SocdMode mode,
        IReadOnlyList<InputKey> downActive,
        IReadOnlyList<InputKey> upActive,
        IReadOnlyList<InputKey> leftActive,
        IReadOnlyList<InputKey> rightActive,
        Func<InputKey, long> getPressOrder)
    {
        ArgumentNullException.ThrowIfNull(downActive);
        ArgumentNullException.ThrowIfNull(upActive);
        ArgumentNullException.ThrowIfNull(leftActive);
        ArgumentNullException.ThrowIfNull(rightActive);
        ArgumentNullException.ThrowIfNull(getPressOrder);

        var vertical = Resolve(mode, downActive, upActive, getPressOrder);
        var horizontal = Resolve(mode, leftActive, rightActive, getPressOrder);

        return (vertical < 0 ? (int)XboxDpadDirection.Down : vertical > 0 ? (int)XboxDpadDirection.Up : 0)
            | (horizontal < 0 ? (int)XboxDpadDirection.Left : horizontal > 0 ? (int)XboxDpadDirection.Right : 0);
    }
}
