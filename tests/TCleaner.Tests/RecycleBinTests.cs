using TCleaner.Core.Junk;

namespace TCleaner.Tests;

/// <summary>Настоящая корзина в тестах не очищается: вместо неё используется подставная.</summary>
public class RecycleBinTests
{
    [Fact]
    public void Empties_the_bin_the_user_saw()
    {
        var bin = new FakeBin { State = new RecycleBinState(500, 3) };

        Assert.Equal((500L, null), RecycleBinCleaner.Empty(bin, new RecycleBinState(500, 3)));
        Assert.Equal(1, bin.EmptyCalls);
    }

    [Fact]
    public void Keeps_a_bin_that_changed_after_the_scan()
    {
        var bin = new FakeBin { State = new RecycleBinState(900, 4) };

        Assert.Equal((0L, SkipReason.Changed), RecycleBinCleaner.Empty(bin, new RecycleBinState(500, 3)));
        Assert.Equal(0, bin.EmptyCalls);
    }

    [Fact]
    public void Real_bin_can_be_queried()
    {
        var state = new ShellRecycleBin().Query();

        Assert.True(state.Size >= 0 && state.ItemCount >= 0);
    }

    private sealed class FakeBin : IRecycleBin
    {
        public RecycleBinState State;
        public int EmptyCalls;

        public RecycleBinState Query() => State;

        public bool Empty()
        {
            EmptyCalls++;
            State = default;
            return true;
        }
    }
}
