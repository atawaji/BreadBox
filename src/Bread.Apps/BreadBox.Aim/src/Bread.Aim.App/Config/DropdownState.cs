namespace Bread.Aim.Config;

public class DropdownState : BaseSettings
{
    public MovementPathType MovementPathType
    {
        get;
        set => SetField(ref field, value);
    } = MovementPathType.Bezier;

    public OverlayDrawingMethod OverlayDrawingMethod
    {
        get;
        set => SetField(ref field, value);
    } = OverlayDrawingMethod.WpfWindowCanvas;

    public PredictionMethod PredictionMethod
    {
        get;
        set => SetField(ref field, value);
    } = PredictionMethod.KalmanFilter;

    public DetectionAreaType DetectionAreaType
    {
        get;
        set => SetField(ref field, value);
    } = DetectionAreaType.ClosestToCenter;
}
