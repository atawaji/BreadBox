namespace Bread.Core.Translation;

using System.Collections.Generic;
using Bread.Core.Domain;
using Bread.Core.Preset;

/// <summary>
/// Resolves input-key to gamepad-control mappings from a preset.
/// </summary>
/// <remarks>
/// Pure, dependency-free evaluation: given a preset and an input key, returns the
/// mappings for each function type. Independently testable — no gamepad, slot, or
/// device coupling.
/// </remarks>
public sealed class MappingEngine
{
    /// <summary>
    /// Gets all mappings for <paramref name="inputKey"/> targeting <paramref name="functionType"/>
    /// in <paramref name="preset"/>. Returns an empty list when the key is unmapped.
    /// </summary>
    public IReadOnlyList<Mapping> GetMappings(IPreset preset, InputKey inputKey, FunctionType functionType)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var filtered = preset.FilterByKey(inputKey);
        var mappings = new List<Mapping>();

        switch (functionType)
        {
            case FunctionType.Button:
                foreach (var presetButton in filtered.Buttons)
                {
                    mappings.Add(new Mapping(presetButton.Button, preset.GetKeys(presetButton)));
                }

                foreach (var customFunction in filtered.CustomFunctions)
                {
                    var xboxFunction = (XboxCustomFunction)customFunction.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxFunction) == functionType)
                    {
                        var button = (uint)CustomFunctionHelper.GetXboxButton(xboxFunction);
                        mappings.Add(new Mapping(button, preset.GetKeys(customFunction)));
                    }
                }

                break;

            case FunctionType.Axis:
                foreach (var presetAxis in filtered.Axes)
                {
                    mappings.Add(new Mapping(presetAxis.Axis, preset.GetKeys(presetAxis), presetAxis.Value));
                }

                foreach (var presetCustom in filtered.CustomFunctions)
                {
                    var xboxCustomFunction = (XboxCustomFunction)presetCustom.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxCustomFunction) == functionType)
                    {
                        var axis = CustomFunctionHelper.GetXboxAxis(xboxCustomFunction, out var pos);
                        mappings.Add(new Mapping((uint)axis, preset.GetKeys(presetCustom), (short)pos));
                    }
                }

                break;

            case FunctionType.Dpad:
                foreach (var presetDpad in filtered.Dpads)
                {
                    mappings.Add(new Mapping((uint)presetDpad.Direction, preset.GetKeys(presetDpad)));
                }

                foreach (var customDpad in filtered.CustomFunctions)
                {
                    var xboxFunction = (XboxCustomFunction)customDpad.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxFunction) == functionType)
                    {
                        var direction = CustomFunctionHelper.GetDpadDirection(xboxFunction);
                        mappings.Add(new Mapping((uint)direction, preset.GetKeys(customDpad)));
                    }
                }

                break;

            case FunctionType.Trigger:
                foreach (var presetTrigger in filtered.Triggers)
                {
                    mappings.Add(new Mapping(presetTrigger.Trigger, preset.GetKeys(presetTrigger)));
                }

                foreach (var customFunction in filtered.CustomFunctions)
                {
                    var xboxFunction = (XboxCustomFunction)customFunction.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxFunction) == functionType)
                    {
                        var trigger = (uint)CustomFunctionHelper.GetXboxTrigger(xboxFunction);
                        mappings.Add(new Mapping(trigger, preset.GetKeys(customFunction)));
                    }
                }

                break;
        }

        return mappings;
    }
}
