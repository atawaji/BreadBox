namespace Bread.Desktop.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bread.Desktop.Services;

/// <summary>
/// Verifies the wheel routing helpers that keep pages scrollable over ComboBoxes and inside
/// nested scroll areas, using real Avalonia controls laid out in a headless window.
/// </summary>
public sealed class ScrollWheelRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ScrollWheelRoutingTests).Assembly);

    private static void RunOnUi(Action action) =>
        Session.Dispatch(action, CancellationToken.None).GetAwaiter().GetResult();

    private sealed class TestWindow : IDisposable
    {
        public TestWindow(Control content)
        {
            Window = new Window
            {
                Width = 480,
                Height = 320,
                WindowDecorations = WindowDecorations.None,
                Content = content,
            };
            Window.Show();
            Pump(Window);
        }

        public Window Window { get; }

        public void Dispose()
        {
            Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Pump(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static double ScrollableHeight(ScrollViewer viewer) =>
        Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);

    private static double ScrollableWidth(ScrollViewer viewer) =>
        Math.Max(0, viewer.Extent.Width - viewer.Viewport.Width);

    /// <summary>
    /// Raises one or more mouse wheel notches the way Avalonia input does: a single routed
    /// pointer-wheel event that tunnels from the root down to the source and then bubbles.
    /// </summary>
    private static bool RaiseWheelLikeInput(TestWindow host, Interactive source, int delta)
    {
        var args = new PointerWheelEventArgs(
            source,
            new Pointer(1, PointerType.Mouse, isPrimary: true),
            host.Window,
            new Point(10, 10),
            timestamp: 0,
            new PointerPointProperties(),
            KeyModifiers.None,
            new Vector(0, delta / 120.0))
        {
            RoutedEvent = InputElement.PointerWheelChangedEvent,
        };
        source.RaiseEvent(args);
        Pump(host.Window);
        return args.Handled;
    }

    private static (ComboBox Combo, ScrollViewer Viewer, TestWindow Host) BuildComboBoxInScrollViewer()
    {
        var combo = new ComboBox
        {
            ItemsSource = new[] { "One", "Two", "Three" },
            SelectedIndex = 1,
            Width = 120,
        };
        var panel = new StackPanel();
        panel.Children.Add(combo);
        panel.Children.Add(new Border { Height = 800, Width = 200 });
        var viewer = new ScrollViewer
        {
            Content = panel,
            Width = 300,
            Height = 150,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var host = new TestWindow(viewer);
        return (combo, viewer, host);
    }

    [Fact]
    public void ClosedComboBox_RoutesWheelToAncestorScrollViewer_WithoutChangingSelection()
    {
        RunOnUi(() =>
        {
            var (combo, viewer, host) = BuildComboBoxInScrollViewer();
            using var _ = host;
            Assert.True(ScrollableHeight(viewer) > 0, "Test setup: the ScrollViewer must be scrollable.");

            var handled = ComboBoxWheelRouter.Route(combo, -120);
            Pump(host.Window);

            Assert.True(handled);
            Assert.True(viewer.Offset.Y > 0, "Expected the ancestor ScrollViewer to move down.");
            Assert.Equal(1, combo.SelectedIndex);
        });
    }

    [Fact]
    public void ClosedComboBox_PreviewWheelEvent_IsConsumedBeforeSelectionCanChange()
    {
        RunOnUi(() =>
        {
            ComboBoxWheelRouter.Register();
            var (combo, viewer, host) = BuildComboBoxInScrollViewer();
            using var _ = host;
            Assert.True(ScrollableHeight(viewer) > 0, "Test setup: the ScrollViewer must be scrollable.");

            var handled = RaiseWheelLikeInput(host, combo, -120);

            Assert.True(handled);
            Assert.Equal(1, combo.SelectedIndex);
            Assert.True(viewer.Offset.Y > 0, "Expected the wheel to scroll the ancestor ScrollViewer.");
        });
    }

    [Fact]
    public void WheelRouter_IgnoresZeroDelta()
    {
        RunOnUi(() =>
        {
            var (combo, _, host) = BuildComboBoxInScrollViewer();
            using var __ = host;
            Assert.False(ComboBoxWheelRouter.Route(combo, 0));
        });
    }

    [Fact]
    public void NestedScroll_ChainsWheelToOuterPage_WhenInnerViewerIsAtItsEnd()
    {
        RunOnUi(() =>
        {
            ComboBoxWheelRouter.Register();
            ScrollViewerWheelChaining.Register();

            var innerContent = new StackPanel();
            innerContent.Children.Add(new Border { Height = 20, Width = 200 });
            innerContent.Children.Add(new Border { Height = 600, Width = 200 });
            var inner = new ScrollViewer
            {
                Content = innerContent,
                Height = 80,
                Width = 250,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            var outerContent = new StackPanel();
            outerContent.Children.Add(new Border { Height = 200, Width = 200 });
            outerContent.Children.Add(inner);
            outerContent.Children.Add(new Border { Height = 400, Width = 200 });
            var outer = new ScrollViewer
            {
                Content = outerContent,
                Height = 150,
                Width = 300,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            using var host = new TestWindow(outer);

            Assert.True(ScrollableHeight(inner) > 0, "Test setup: inner ScrollViewer must be scrollable.");
            Assert.True(ScrollableHeight(outer) > 0, "Test setup: outer ScrollViewer must be scrollable.");

            // With room left, the inner viewer keeps the wheel.
            var firstNotchHandled = RaiseWheelLikeInput(host, innerContent.Children[1], -120);
            Assert.True(firstNotchHandled);
            Assert.True(inner.Offset.Y > 0, "Expected the inner ScrollViewer to scroll first.");
            Assert.Equal(0, outer.Offset.Y);

            // Once the inner viewer is at its end, the next notch moves the page instead.
            inner.Offset = new Vector(inner.Offset.X, ScrollableHeight(inner));
            Pump(host.Window);
            var boundaryNotchHandled = RaiseWheelLikeInput(host, innerContent.Children[1], -120);
            Assert.True(boundaryNotchHandled);
            Assert.True(
                outer.Offset.Y > 0,
                $"Expected the wheel to chain to the outer ScrollViewer. outerOffset={outer.Offset.Y} outerScrollable={ScrollableHeight(outer)} innerOffset={inner.Offset.Y} innerScrollable={ScrollableHeight(inner)} innerCanScroll={ScrollViewerWheelChaining.CanScroll(inner, -120)} outerCanScroll={ScrollViewerWheelChaining.CanScroll(outer, -120)}");
        });
    }

    [Fact]
    public void ClosedComboBox_InNestedViewerAtBoundary_ChainsWheelToOuterPage()
    {
        RunOnUi(() =>
        {
            ComboBoxWheelRouter.Register();
            ScrollViewerWheelChaining.Register();

            var combo = new ComboBox
            {
                ItemsSource = new[] { "One", "Two", "Three" },
                SelectedIndex = 1,
                Width = 120,
            };
            var innerContent = new StackPanel();
            innerContent.Children.Add(combo);
            innerContent.Children.Add(new Border { Height = 600, Width = 200 });
            var inner = new ScrollViewer
            {
                Content = innerContent,
                Height = 80,
                Width = 250,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            var outerContent = new StackPanel();
            outerContent.Children.Add(new Border { Height = 200, Width = 200 });
            outerContent.Children.Add(inner);
            outerContent.Children.Add(new Border { Height = 400, Width = 200 });
            var outer = new ScrollViewer
            {
                Content = outerContent,
                Height = 150,
                Width = 300,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            using var host = new TestWindow(outer);

            Assert.True(ScrollableHeight(inner) > 0, "Test setup: inner ScrollViewer must be scrollable.");
            Assert.True(ScrollableHeight(outer) > 0, "Test setup: outer ScrollViewer must be scrollable.");

            // With room left in the inner viewer, the wheel over the closed ComboBox scrolls the
            // inner list and leaves the selection and page alone.
            var firstHandled = RaiseWheelLikeInput(host, combo, -120);
            Assert.True(firstHandled);
            Assert.True(inner.Offset.Y > 0, "Expected the inner ScrollViewer to scroll first.");
            Assert.Equal(0, outer.Offset.Y);
            Assert.Equal(1, combo.SelectedIndex);

            // Once the inner viewer is at its end, the wheel over the ComboBox moves the outer page
            // instead of being swallowed by the ComboBox or the finished inner list.
            inner.Offset = new Vector(inner.Offset.X, ScrollableHeight(inner));
            Pump(host.Window);
            var boundaryHandled = RaiseWheelLikeInput(host, combo, -120);
            Assert.True(boundaryHandled);
            Assert.True(
                outer.Offset.Y > 0,
                $"Expected the ComboBox wheel to chain to the outer ScrollViewer. outerOffset={outer.Offset.Y} outerScrollable={ScrollableHeight(outer)} innerOffset={inner.Offset.Y} innerScrollable={ScrollableHeight(inner)} innerCanScroll={ScrollViewerWheelChaining.CanScroll(inner, -120)} outerCanScroll={ScrollViewerWheelChaining.CanScroll(outer, -120)}");
            Assert.Equal(1, combo.SelectedIndex);
        });
    }

    [Fact]
    public void ClosedComboBox_WithoutScrollableAncestor_ConsumesWheelWithoutChangingSelection()
    {
        RunOnUi(() =>
        {
            var combo = new ComboBox
            {
                ItemsSource = new[] { "One", "Two", "Three" },
                SelectedIndex = 1,
                Width = 120,
            };
            var panel = new StackPanel { Width = 200 };
            panel.Children.Add(combo);
            using var host = new TestWindow(panel);

            var handled = ComboBoxWheelRouter.Route(combo, -120);

            Assert.True(handled);
            Assert.Equal(1, combo.SelectedIndex);
        });
    }

    [Fact]
    public void Register_CanBeCalledRepeatedly_WithoutDoubleScrolling()
    {
        RunOnUi(() =>
        {
            ComboBoxWheelRouter.Register();
            ComboBoxWheelRouter.Register();
            ScrollViewerWheelChaining.Register();
            ScrollViewerWheelChaining.Register();
            var (combo, viewer, host) = BuildComboBoxInScrollViewer();
            using var _ = host;
            Assert.True(ScrollableHeight(viewer) > 0, "Test setup: the ScrollViewer must be scrollable.");

            var handled = RaiseWheelLikeInput(host, combo, -120);

            Assert.True(handled);
            Assert.Equal(1, combo.SelectedIndex);
            // One notch moves exactly one router step (max(48, viewportHeight * 0.12) = 48),
            // proving repeated Register calls did not stack duplicate handlers.
            Assert.Equal(48, viewer.Offset.Y, 1);
        });
    }

    [Fact]
    public void ScrollChaining_HorizontalOnlyViewer_IsNeverReportedAsVerticallyScrollable()
    {
        RunOnUi(() =>
        {
            var viewer = new ScrollViewer
            {
                Content = new Border { Width = 600, Height = 40 },
                Width = 120,
                Height = 80,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            using var host = new TestWindow(viewer);

            Assert.True(ScrollableWidth(viewer) > 0, "Test setup: horizontal scrolling expected.");
            Assert.Equal(0, ScrollableHeight(viewer));
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, -120));
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, 120));
        });
    }

    [Fact]
    public void ScrollChaining_OnlyReportsMovementWhenTheViewerHasRoom()
    {
        RunOnUi(() =>
        {
            var (_, viewer, host) = BuildComboBoxInScrollViewer();
            using var _ = host;
            Assert.True(ScrollableHeight(viewer) > 0, "Test setup: the ScrollViewer must be scrollable.");

            // At the top: wheel down can move, wheel up cannot.
            Assert.True(ScrollViewerWheelChaining.CanScroll(viewer, -120));
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, 120));

            viewer.Offset = new Vector(viewer.Offset.X, ScrollableHeight(viewer));
            Pump(host.Window);

            // At the bottom: wheel up can move, wheel down cannot and should chain out.
            Assert.True(ScrollViewerWheelChaining.CanScroll(viewer, 120));
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, -120));
        });
    }
}
