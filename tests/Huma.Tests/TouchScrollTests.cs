using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Huma.Tests;

/// <summary>A finger scrolls HDE's windows, as it does everywhere in Windows.</summary>
public class TouchScrollTests
{
    /// <summary>A finger that only this window feels.</summary>
    private sealed class Finger(PresentationSource source) : TouchDevice(7)
    {
        private Point _at;
        public void Down(Point at) { _at = at; SetActiveSource(source); Activate(); ReportDown(); }
        public void Move(Point at) { _at = at; ReportMove(); }
        public void Up() { ReportUp(); Deactivate(); }
        public override TouchPoint GetTouchPoint(IInputElement? to)
        {
            var root = (Visual)source.RootVisual;
            var at = to is Visual v && v != root ? root.TransformToDescendant(v)?.Transform(_at) ?? _at : _at;
            return new TouchPoint(this, at, new Rect(at, new Size(1, 1)), TouchAction.Move);
        }
        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement to) => [GetTouchPoint(to)];
    }

    private static void InWindow(FrameworkElement content, Action<HwndSource> work)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
        TouchScroll.Start();
        // Never shown: the finger is put in by hand.
        using var source = new HwndSource(new HwndSourceParameters("touch test", 300, 200) { WindowStyle = 0 }) { RootVisual = content };
        content.Measure(new Size(300, 200));
        content.Arrange(new Rect(0, 0, 300, 200));
        content.UpdateLayout();
        work(source);
    }

    private static void OnSta(Action work)
    {
        Exception? failed = null;
        var thread = new Thread(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failed);
    }

    private static void Swipe(HwndSource source, Point from, Vector by)
    {
        var finger = new Finger(source);
        finger.Down(from);
        for (var i = 1; i <= 10; i++)
        {
            finger.Move(from + by * i / 10);
            Thread.Sleep(5);
            source.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        }
        finger.Up();
        ((UIElement)source.RootVisual).UpdateLayout();
    }

    [Fact]
    public void A_page_follows_the_finger() => OnSta(() =>
    {
        var page = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Height = 2000, Background = Brushes.White } };
        InWindow(page, source =>
        {
            Swipe(source, new Point(100, 150), new Vector(0, -100));
            Assert.InRange(page.VerticalOffset, 60, 400);
            var before = page.VerticalOffset;
            Swipe(source, new Point(100, 50), new Vector(0, 50));
            Assert.True(page.VerticalOffset < before);
        });
    });

    [Fact]
    public void A_list_with_nothing_more_leaves_the_finger_to_the_page_around_it() => OnSta(() =>
    {
        var list = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 150, Content = new Border { Height = 50, Background = Brushes.White } };
        var page = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new StackPanel { Children = { list, new Border { Height = 2000 } } } };
        InWindow(page, source =>
        {
            Swipe(source, new Point(100, 45), new Vector(0, -40));
            Assert.Equal(PanningMode.None, list.PanningMode);
            Assert.True(page.VerticalOffset > 0);
        });
    });

    [Fact]
    public void A_scroll_bar_and_a_choice_of_the_windows_own_are_left_alone() => OnSta(() =>
    {
        var own = new ScrollViewer { PanningMode = PanningMode.HorizontalOnly, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Content = new Border { Height = 2000, Background = Brushes.White } };
        InWindow(own, source =>
        {
            Swipe(source, new Point(100, 150), new Vector(0, -100));
            Assert.Equal(PanningMode.HorizontalOnly, own.PanningMode);
            Assert.Equal(0, own.VerticalOffset);
        });
        var page = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Content = new Border { Height = 2000, Background = Brushes.White } };
        InWindow(page, source =>
        {
            Swipe(source, new Point(296, 100), new Vector(0, 5)); // on its scroll bar
            Assert.Equal(PanningMode.None, page.PanningMode);
            Swipe(source, new Point(100, 150), new Vector(0, -100)); // then on the page
            Assert.True(page.VerticalOffset > 0);
        });
    });

    [Theory]
    [InlineData(false, false, PanningMode.None)]
    [InlineData(false, true, PanningMode.VerticalOnly)]
    [InlineData(true, false, PanningMode.HorizontalOnly)]
    [InlineData(true, true, PanningMode.Both)]
    public void Only_the_ways_there_is_more_to_see(bool across, bool down, PanningMode mode) => Assert.Equal(mode, TouchScroll.For(across, down));
}
