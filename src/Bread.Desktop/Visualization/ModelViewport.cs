namespace Bread.Desktop.Visualization;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

/// <summary>
/// Interactive WPF <see cref="Viewport3D"/> host with orbit/pan/zoom camera controls and
/// ray-based part picking. Used by the visual mapper to display real 3D keyboard and
/// controller models.
/// </summary>
public sealed class ModelViewport : UserControl
{
    private const double FieldOfViewDegrees = 38.0;
    private const double MinPitchDegrees = 8.0;
    private const double MaxPitchDegrees = 86.0;
    private const double OrbitSensitivity = 0.32;

    private readonly Viewport3D _viewport = new() { ClipToBounds = true };
    private readonly PerspectiveCamera _camera = new()
    {
        FieldOfView = FieldOfViewDegrees,
        NearPlaneDistance = 0.01,
        FarPlaneDistance = 100.0,
    };

    private readonly ModelVisual3D _modelHost = new();
    private readonly AmbientLight _ambientLight = new(Color.FromRgb(0x38, 0x3A, 0x42));
    private readonly DirectionalLight _keyLight = new(Color.FromRgb(0xD0, 0xD2, 0xDA), new Vector3D(0, -1, -0.5));
    private readonly DirectionalLight _fillLight = new(Color.FromRgb(0x58, 0x66, 0x82), new Vector3D(-0.4, -0.45, -0.8));

    private readonly TextBlock _hoverText = new()
    {
        Foreground = Brushes.White,
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
    };

    private readonly Border _hoverBadge;
    private readonly TextBlock _messageText;
    private readonly Dictionary<GeometryModel3D, VisualModelPart> _partLookup = new();

    private VisualModel? _model;
    private double _defaultYaw;
    private double _defaultPitch = 58.0;
    private double _yaw;
    private double _pitch = 58.0;
    private double _distance = 4.0;
    private Point3D _target;
    private bool _hasUserView;

    private VisualModelPart? _hoveredPart;
    private bool _leftDown;
    private bool _leftDragging;
    private Point _leftDownPosition;
    private Point _lastMousePosition;
    private MouseButton? _panButton;

    public ModelViewport()
    {
        ClipToBounds = true;
        Focusable = false;

        _viewport.Camera = _camera;
        var sceneRoot = new ModelVisual3D();
        sceneRoot.Children.Add(new ModelVisual3D { Content = _ambientLight });
        sceneRoot.Children.Add(new ModelVisual3D { Content = _keyLight });
        sceneRoot.Children.Add(new ModelVisual3D { Content = _fillLight });
        sceneRoot.Children.Add(_modelHost);
        _viewport.Children.Add(sceneRoot);

        _hoverBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEB, 0x1B, 0x24, 0x33)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x7A, 0x8A, 0xA4)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(12, 5, 12, 5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 0, 0),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Child = _hoverText,
        };

        var hintText = new TextBlock
        {
            Text = "Drag: orbit  ·  Right-drag: pan  ·  Scroll: zoom  ·  Double-click: reset",
            Foreground = new SolidColorBrush(Color.FromRgb(0xDC, 0xE2, 0xEC)),
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
        };
        var hintBar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x1B, 0x24, 0x33)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 5, 10, 5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 10),
            IsHitTestVisible = false,
            Child = hintText,
        };

        var resetLabel = new TextBlock
        {
            Text = "Reset view",
            Foreground = Brushes.White,
            FontSize = 11,
        };
        var resetButton = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x22, 0x2D, 0x3E)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x7A, 0x8A, 0xA4)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 5, 10, 5),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 10, 0),
            Cursor = Cursors.Hand,
            Child = resetLabel,
        };
        resetButton.MouseLeftButtonDown += (_, e) =>
        {
            ResetView();
            e.Handled = true;
        };

        _messageText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x93, 0xA3)),
            FontSize = 13,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 320,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };

        var root = new Grid { Background = Brushes.Transparent };
        root.Children.Add(_viewport);
        root.Children.Add(_messageText);
        root.Children.Add(hintBar);
        root.Children.Add(_hoverBadge);
        root.Children.Add(resetButton);
        Content = root;

        Loaded += (_, _) =>
        {
            if (_model is not null && !_hasUserView)
            {
                ResetView();
            }
        };
    }

    /// <summary>Raised when an interactive part is clicked; <see langword="null"/> means empty space.</summary>
    public event Action<VisualModelPart?>? PartClicked;

    /// <summary>Raised when the interactive part under the pointer changes.</summary>
    public event Action<VisualModelPart?>? HoverChanged;

    /// <summary>The model currently displayed, if any.</summary>
    public VisualModel? Model => _model;

    /// <summary>
    /// Displays the given model with the supplied default camera orientation. Passing
    /// <see langword="null"/> clears the scene.
    /// </summary>
    public void SetModel(VisualModel? model, double defaultYawDegrees, double defaultPitchDegrees)
    {
        _model = model;
        _defaultYaw = defaultYawDegrees;
        _defaultPitch = defaultPitchDegrees;
        _modelHost.Content = model?.Root;

        _partLookup.Clear();
        if (model is not null)
        {
            foreach (var part in model.Parts)
            {
                _partLookup[part.Geometry] = part;
            }
        }

        SetHoveredPart(null);
        _hasUserView = false;
        ResetView();
    }

    /// <summary>Shows a centered placeholder/error message, or clears it when null/empty.</summary>
    public void SetMessage(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            _messageText.Text = string.Empty;
            _messageText.Visibility = Visibility.Collapsed;
        }
        else
        {
            _messageText.Text = message;
            _messageText.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Updates the hover badge shown near the top of the viewport.</summary>
    public void SetHoverText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            _hoverBadge.Visibility = Visibility.Collapsed;
            _hoverText.Text = string.Empty;
            return;
        }

        _hoverText.Text = text;
        _hoverBadge.Visibility = Visibility.Visible;
    }

    /// <summary>Restores the fitted default camera view.</summary>
    public void ResetView()
    {
        if (_model is null)
        {
            UpdateCamera();
            return;
        }

        _target = _model.Center;
        _distance = ComputeFitDistance();
        _yaw = _defaultYaw;
        _pitch = _defaultPitch;
        _hasUserView = false;
        UpdateCamera();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_model is null)
        {
            return;
        }

        if (_hasUserView)
        {
            UpdateCamera();
        }
        else
        {
            ResetView();
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_model is null)
        {
            return;
        }

        var position = e.GetPosition(_viewport);

        if (e.ChangedButton == MouseButton.Left)
        {
            if (e.ClickCount >= 2)
            {
                ResetView();
                e.Handled = true;
                return;
            }

            _leftDown = true;
            _leftDragging = false;
            _leftDownPosition = position;
            _lastMousePosition = position;
            CaptureMouse();
            e.Handled = true;
        }
        else if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panButton = e.ChangedButton;
            _lastMousePosition = position;
            CaptureMouse();
            UpdateCursor();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_model is null)
        {
            return;
        }

        var position = e.GetPosition(_viewport);

        if (_panButton is not null)
        {
            var delta = position - _lastMousePosition;
            _lastMousePosition = position;
            PanBy(delta);
            e.Handled = true;
            return;
        }

        if (_leftDown)
        {
            var delta = position - _lastMousePosition;
            _lastMousePosition = position;

            if (!_leftDragging)
            {
                var moved = position - _leftDownPosition;
                if (Math.Abs(moved.X) < 4.0 && Math.Abs(moved.Y) < 4.0)
                {
                    return;
                }

                _leftDragging = true;
                SetHoveredPart(null);
                UpdateCursor();
            }

            _yaw -= delta.X * OrbitSensitivity;
            _pitch = Math.Clamp(_pitch + (delta.Y * OrbitSensitivity), MinPitchDegrees, MaxPitchDegrees);
            _hasUserView = true;
            UpdateCamera();
            e.Handled = true;
            return;
        }

        UpdateHover(position);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        var position = e.GetPosition(_viewport);

        if (e.ChangedButton == MouseButton.Left && _leftDown)
        {
            var wasDragging = _leftDragging;
            _leftDown = false;
            _leftDragging = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }

            _lastMousePosition = position;
            if (!wasDragging)
            {
                var hit = HitTestPart(position)?.ResolveTarget();
                PartClicked?.Invoke(hit);
                e.Handled = true;
            }

            UpdateHover(position);
            return;
        }

        if (_panButton is not null && e.ChangedButton == _panButton.Value)
        {
            _panButton = null;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }

            UpdateHover(position);
            e.Handled = true;
        }

        base.OnMouseUp(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_panButton is null && !_leftDown)
        {
            SetHoveredPart(null);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _leftDown = false;
        _leftDragging = false;
        _panButton = null;
        UpdateCursor();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_model is null)
        {
            base.OnMouseWheel(e);
            return;
        }

        var fit = ComputeFitDistance();
        var factor = Math.Pow(0.88, e.Delta / 120.0);
        _distance = Math.Clamp(_distance * factor, Math.Max(0.2, fit * 0.28), fit * 4.5);
        _hasUserView = true;
        UpdateCamera();
        e.Handled = true;
    }

    private void PanBy(Vector delta)
    {
        if (delta.LengthSquared < 1e-6)
        {
            return;
        }

        GetCameraBasis(out _, out var right, out var up);
        var viewportHeight = Math.Max(1.0, _viewport.ActualHeight);
        var worldPerPixel = 2.0 * _distance * Math.Tan(FieldOfViewDegrees * Math.PI / 360.0) / viewportHeight;

        _target -= right * (delta.X * worldPerPixel);
        _target += up * (delta.Y * worldPerPixel);
        _hasUserView = true;
        UpdateCamera();
    }

    private void UpdateHover(Point position)
    {
        var target = HitTestPart(position)?.ResolveTarget();
        SetHoveredPart(target);
    }

    private void SetHoveredPart(VisualModelPart? part)
    {
        if (ReferenceEquals(_hoveredPart, part))
        {
            UpdateCursor();
            return;
        }

        _hoveredPart = part;
        HoverChanged?.Invoke(part);
        UpdateCursor();
    }

    private void UpdateCursor()
    {
        if (_leftDragging || _panButton is not null)
        {
            Cursor = Cursors.SizeAll;
        }
        else if (_hoveredPart is not null)
        {
            Cursor = Cursors.Hand;
        }
        else
        {
            Cursor = Cursors.Arrow;
        }
    }

    private VisualModelPart? HitTestPart(Point position)
    {
        if (_model is null || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return null;
        }

        VisualModelPart? best = null;
        var bestDistance = double.MaxValue;

        VisualTreeHelper.HitTest(
            _viewport,
            null,
            result =>
            {
                if (result is RayMeshGeometry3DHitTestResult ray &&
                    ray.ModelHit is GeometryModel3D geometry &&
                    _partLookup.TryGetValue(geometry, out var part) &&
                    part.IsVisible &&
                    ray.DistanceToRayOrigin < bestDistance)
                {
                    best = part;
                    bestDistance = ray.DistanceToRayOrigin;
                }

                return HitTestResultBehavior.Continue;
            },
            new PointHitTestParameters(position));

        return best;
    }

    private double ComputeFitDistance()
    {
        if (_model is null)
        {
            return 4.0;
        }

        var width = ActualWidth > 1.0 ? ActualWidth : 600.0;
        var height = ActualHeight > 1.0 ? ActualHeight : 600.0;
        var aspect = width / height;
        var halfVerticalFov = FieldOfViewDegrees * Math.PI / 360.0;
        var tanHalfVertical = Math.Tan(halfVerticalFov);
        var tanHalfHorizontal = tanHalfVertical * aspect;
        var effectiveHalfFov = Math.Min(halfVerticalFov, Math.Atan(tanHalfHorizontal));
        var fit = _model.Radius / Math.Sin(Math.Max(0.05, effectiveHalfFov));
        return fit * 1.04;
    }

    private void GetCameraBasis(out Vector3D look, out Vector3D right, out Vector3D up)
    {
        var pitchRad = _pitch * Math.PI / 180.0;
        var yawRad = _yaw * Math.PI / 180.0;
        var offsetDirection = new Vector3D(
            Math.Sin(yawRad) * Math.Cos(pitchRad),
            Math.Sin(pitchRad),
            Math.Cos(yawRad) * Math.Cos(pitchRad));
        look = -offsetDirection;

        var worldUp = new Vector3D(0, 1, 0);
        right = Vector3D.CrossProduct(look, worldUp);
        if (right.LengthSquared < 1e-8)
        {
            right = new Vector3D(1, 0, 0);
        }

        right.Normalize();
        up = Vector3D.CrossProduct(right, look);
        up.Normalize();
    }

    private void UpdateCamera()
    {
        if (_model is null)
        {
            return;
        }

        GetCameraBasis(out var look, out var right, out var up);
        var offsetDirection = -look;

        _camera.Position = _target + (offsetDirection * _distance);
        _camera.LookDirection = look * _distance;
        _camera.UpDirection = up;
        _camera.NearPlaneDistance = Math.Max(0.01, _distance - (_model.Radius * 2.6));
        _camera.FarPlaneDistance = _distance + (_model.Radius * 5.0) + 1.0;

        var keyDirection = look + (right * 0.35) - (up * 0.60);
        keyDirection.Normalize();
        _keyLight.Direction = keyDirection;
    }
}
