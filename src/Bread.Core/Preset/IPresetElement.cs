namespace Bread.Core.Preset;

using Bread.Core.Domain;

public interface IPresetElement
{
    InputKey Key { get; set; }
    FunctionType FunctionType { get; }
}