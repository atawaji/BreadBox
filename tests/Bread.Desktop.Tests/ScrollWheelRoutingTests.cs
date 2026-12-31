namespace Bread.Desktop.Tests;

using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bread.Desktop.Services;

/// <summary>
/// Verifies the wheel routing helpers that keep pages scrollable over ComboBoxes and inside
/// nested scroll areas. WPF controls need an STA thread; the visual tree is measured and
/// arranged offscreen without showing a window.
/// </summary>
public sealed class ScrollWheelRoutingTests
{
    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA test did not finish in time.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>
    /// Raises the wheel the way WPF input does: the preview event tunnels root-to-source first,
    /// and the bubbling event is only raised when the preview was not handled.
    /// </summary>
    private static bool RaiseWheelLikeInput(UIElement source, int delta)
    {
        var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
            Source = source,
        };
        source.RaiseEvent(preview);
        if (preview.Handled)
        {
            return true;
        }

        var bubble = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent,
            Source = source,
        };
        source.RaiseEvent(bubble);
        return preview.Handled || bubble.Handled;
    }

    private static (ComboBox Combo, ScrollViewer Viewer) BuildComboBoxInScrollViewer()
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
        viewer.Measure(new Size(300, 150));
        viewer.Arrange(new Rect(0, 0, 300, 150));
        viewer.UpdateLayout();
        return (combo, viewer);
    }

    [Fact]
    public void ClosedComboBox_RoutesWheelToAncestorScrollViewer_WithoutChangingSelection()
    {
        RunOnSta(() =>
        {
            var (combo, viewer) = BuildComboBoxInScrollViewer();
            Assert.True(viewer.ScrollableHeight > 0, "Test setup: the ScrollViewer must be scrollable.");

            var handled = ComboBoxWheelRouter.Route(combo, -120);
            viewer.UpdateLayout();

            Assert.True(handled);
            Assert.True(viewer.VerticalOffset > 0, "Expected the ancestor ScrollViewer to move down.");
            Assert.Equal(1, combo.SelectedIndex);
        });
    }

    [Fact]
    public void ClosedComboBox_PreviewWheelEvent_IsConsumedBeforeSelectionCanChange()
    {
        RunOnSta(() =>
        {
            ComboBoxWheelRouter.Register();
            var (combo, viewer) = BuildComboBoxInScrollViewer();
            Assert.True(viewer.ScrollableHeight > 0, "Test setup: the ScrollViewer must be scrollable.");

            var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            {
                RoutedEvent = UIElement.PreviewMouseWheelEvent,
                Source = combo,
            };
            combo.RaiseEvent(args);
            viewer.UpdateLayout();

            Assert.True(args.Handled);
            Assert.Equal(1, combo.SelectedIndex);
            Assert.True(viewer.VerticalOffset > 0, "Expected the wheel to scroll the ancestor ScrollViewer.");
        });
    }

    [Fact]
    public void WheelRouter_IgnoresZeroDelta()
    {
        RunOnSta(() =>
        {
            var (combo, _) = BuildComboBoxInScrollViewer();
            Assert.False(ComboBoxWheelRouter.Route(combo, 0));
        });
    }

    [Fact]
    public void NestedScroll_ChainsWheelToOuterPage_WhenInnerViewerIsAtItsEnd()
    {
        RunOnSta(() =>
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
            outer.Measure(new Size(300, 150));
            outer.Arrange(new Rect(0, 0, 300, 150));
            outer.UpdateLayout();

            Assert.True(inner.ScrollableHeight > 0, "Test setup: inner ScrollViewer must be scrollable.");
            Assert.True(outer.ScrollableHeight > 0, "Test setup: outer ScrollViewer must be scrollable.");

            // With room left, the inner viewer keeps the wheel.
            var firstNotchHandled = RaiseWheelLikeInput((UIElement)innerContent.Children[1], -120);
            inner.UpdateLayout();
            outer.UpdateLayout();
            Assert.True(firstNotchHandled);
            Assert.True(inner.VerticalOffset > 0, "Expected the inner ScrollViewer to scroll first.");
            Assert.Equal(0, outer.VerticalOffset);

            // Once the inner viewer is at its end, the next notch moves the page instead.
            inner.ScrollToVerticalOffset(inner.ScrollableHeight);
            inner.UpdateLayout();
            var boundaryNotchHandled = RaiseWheelLikeInput((UIElement)innerContent.Children[1], -120);
            outer.UpdateLayout();
            Assert.True(boundaryNotchHandled);
            Assert.True(
                outer.VerticalOffset > 0,
                $"Expected the wheel to chain to the outer ScrollViewer. outerOffset={outer.VerticalOffset} outerScrollable={outer.ScrollableHeight} innerOffset={inner.VerticalOffset} innerScrollable={inner.ScrollableHeight} innerCanScroll={ScrollViewerWheelChaining.CanScroll(inner, -120)} outerCanScroll={ScrollViewerWheelChaining.CanScroll(outer, -120)}");
        });
    }

    [Fact]
    public void ClosedComboBox_InNestedViewerAtBoundary_ChainsWheelToOuterPage()
    {
        RunOnSta(() =>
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
            outer.Measure(new Size(300, 150));
            outer.Arrange(new Rect(0, 0, 300, 150));
            outer.UpdateLayout();

            Assert.True(inner.ScrollableHeight > 0, "Test setup: inner ScrollViewer must be scrollable.");
            Assert.True(outer.ScrollableHeight > 0, "Test setup: outer ScrollViewer must be scrollable.");

            // With room left in the inner viewer, the wheel over the closed ComboBox scrolls the
            // inner list and leaves the selection and page alone.
            var firstHandled = RaiseWheelLikeInput(combo, -120);
            inner.UpdateLayout();
            outer.UpdateLayout();
            Assert.True(firstHandled);
            Assert.True(inner.VerticalOffset > 0, "Expected the inner ScrollViewer to scroll first.");
            Assert.Equal(0, outer.VerticalOffset);
            Assert.Equal(1, combo.SelectedIndex);

            // Once the inner viewer is at its end, the wheel over the ComboBox moves the outer page
            // instead of being swallowed by the ComboBox or the finished inner list.
            inner.ScrollToVerticalOffset(inner.ScrollableHeight);
            inner.UpdateLayout();
            var boundaryHandled = RaiseWheelLikeInput(combo, -120);
            outer.UpdateLayout();
            Assert.True(boundaryHandled);
            Assert.True(
                outer.VerticalOffset > 0,
                $"Expected the ComboBox wheel to chain to the outer ScrollViewer. outerOffset={outer.VerticalOffset} outerScrollable={outer.ScrollableHeight} innerOffset={inner.VerticalOffset} innerScrollable={inner.ScrollableHeight} innerCanScroll={ScrollViewerWheelChaining.CanScroll(inner, -120)} outerCanScroll={ScrollViewerWheelChaining.CanScroll(outer, -120)}");
            Assert.Equal(1, combo.SelectedIndex);
        });
    }

    [Fact]
    public void ClosedComboBox_WithoutScrollableAncestor_ConsumesWheelWithoutChangingSelection()
    {
        RunOnSta(() =>
        {
            var combo = new ComboBox
            {
                ItemsSource = new[] { "One", "Two", "Three" },
                SelectedIndex = 1,
                Width = 120,
            };
            var panel = new StackPanel { Width = 200 };
            panel.Children.Add(combo);
            panel.Measure(new Size(200, 100));
            panel.Arrange(new Rect(0, 0, 200, 100));
            panel.UpdateLayout();

            var handled = ComboBoxWheelRouter.Route(combo, -120);

            Assert.True(handled);
            Assert.Equal(1, combo.SelectedIndex);
        });
    }

    [Fact]
    public void Register_CanBeCalledRepeatedly_WithoutDoubleScrolling()
    {
        RunOnSta(() =>
        {
            ComboBoxWheelRouter.Register();
            ComboBoxWheelRouter.Register();
            ScrollViewerWheelChaining.Register();
            ScrollViewerWheelChaining.Register();
            var (combo, viewer) = BuildComboBoxInScrollViewer();
            Assert.True(viewer.ScrollableHeight > 0, "Test setup: the ScrollViewer must be scrollable.");

            var handled = RaiseWheelLikeInput(combo, -120);
            viewer.UpdateLayout();

            Assert.True(handled);
            Assert.Equal(1, combo.SelectedIndex);
            // One notch moves exactly one router step (max(48, viewportHeight * 0.12) = 48),
            // proving repeated Register calls did not stack duplicate handlers.
            Assert.Equal(48, viewer.VerticalOffset, 1);
        });
    }

    [Fact]
    public void ScrollChaining_HorizontalOnlyViewer_IsNeverReportedAsVerticallyScrollable()
    {
        RunOnSta(() =>
        {
            var viewer = new ScrollViewer
            {
                Content = new Border { Width = 600, Height = 40 },
                Width = 120,
                Height = 80,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            viewer.Measure(new Size(120, 80));
            viewer.Arrange(new Rect(0, 0, 120, 80));
            viewer.UpdateLayout();

            Assert.True(viewer.ScrollableWidth > 0, "Test setup: horizontal scrolling expected.");
            Assert.Equal(0, viewer.ScrollableHeight);
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, -120));
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, 120));
        });
    }

    [Fact]
    public void ScrollChaining_OnlyReportsMovementWhenTheViewerHasRoom()
    {
        RunOnSta(() =>
        {
            var (_, viewer) = BuildComboBoxInScrollViewer();
            Assert.True(viewer.ScrollableHeight > 0, "Test setup: the ScrollViewer must be scrollable.");

            // At the top: wheel down can move, wheel up cannot.
            Assert.True(ScrollViewerWheelChaining.CanScroll(viewer, -120));
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, 120));

            viewer.ScrollToVerticalOffset(viewer.ScrollableHeight);
            viewer.UpdateLayout();

            // At the bottom: wheel up can move, wheel down cannot and should chain out.
            Assert.True(ScrollViewerWheelChaining.CanScroll(viewer, 120));
            Assert.False(ScrollViewerWheelChaining.CanScroll(viewer, -120));
        });
    }
}
