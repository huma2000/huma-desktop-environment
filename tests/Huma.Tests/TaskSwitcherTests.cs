using Huma.Core.Native;

namespace Huma.Tests;

/// <summary>v0.34: HDE's Alt+Tab and Win+Tab.</summary>
public class TaskSwitcherTests
{
    [Theory]
    [InlineData(5, 1, false, 1)]  // Alt+Tab: the window used before
    [InlineData(5, -1, false, 4)] // Alt+Shift+Tab: the oldest
    [InlineData(1, 1, false, 0)]  // only one window
    [InlineData(5, 0, true, 0)]   // Win+Tab: the one in front
    public void The_first_choice_is_the_window_used_before(int count, int step, bool sticky, int first) =>
        Assert.Equal(first, TaskSwitcher.FirstChoice(count, step, sticky));

    [Theory]
    [InlineData(4, 1, 5, 0)]
    [InlineData(0, -1, 5, 4)]
    [InlineData(2, 1, 5, 3)]
    [InlineData(0, 1, 0, 0)]
    public void Moving_goes_round_at_either_end(int index, int step, int count, int next) =>
        Assert.Equal(next, TaskSwitcher.Wrap(index, step, count));
}
