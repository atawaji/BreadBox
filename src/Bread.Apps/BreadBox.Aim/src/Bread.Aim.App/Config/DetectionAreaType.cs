using System.ComponentModel;

namespace Bread.Aim.Config;

public enum DetectionAreaType
{
    [Description("Closest to Center")]
    ClosestToCenter,

    [Description("Closest to Mouse")]
    ClosestToMouse,
}