namespace Bread.Core.Translation;

using Bread.Core.Domain;

/// <summary>
/// A single input-key to gamepad-control binding resolved for one key event.
/// </summary>
/// <param name="Function">The gamepad control id (button, trigger, axis or dpad direction flags).</param>
/// <param name="Keys">All input keys bound to the same gamepad control.</param>
/// <param name="TargetValue">Target axis position (only used for axis mappings).</param>
public sealed record Mapping(uint Function, List<InputKey> Keys, short? TargetValue = null);
