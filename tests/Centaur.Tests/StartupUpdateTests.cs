using Centaur.App;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// When a downloaded update may be applied. Applying one makes Velopack terminate every process
/// running from the install folder, and for a terminal that means every shell in every other
/// open window - so it only happens when this is the only Centaur running from there.
/// </summary>
public class StartupUpdateTests
{
    const string installed = @"C:\Users\me\AppData\Local\Centaur\current\Centaur.App.exe";

    [Fact]
    public void Nothing_pending_means_nothing_to_apply()
    {
        Assert.False(
            StartupUpdate.ShouldApply(updatePending: false, 1, installed, [(1, installed)])
        );
    }

    [Fact]
    public void A_pending_update_is_applied_when_this_is_the_only_instance()
    {
        Assert.True(StartupUpdate.ShouldApply(updatePending: true, 1, installed, [(1, installed)]));
    }

    [Fact]
    public void A_pending_update_waits_while_another_window_is_open()
    {
        Assert.False(
            StartupUpdate.ShouldApply(
                updatePending: true,
                1,
                installed,
                [(1, installed), (2, installed)]
            )
        );
    }

    [Fact]
    public void The_path_comparison_ignores_case()
    {
        // Windows paths are case-insensitive, and Velopack's own sweep compares them lowercased.
        Assert.False(
            StartupUpdate.ShouldApply(
                updatePending: true,
                1,
                installed,
                [(1, installed), (2, installed.ToUpperInvariant())]
            )
        );
    }

    [Fact]
    public void A_build_running_from_somewhere_else_does_not_hold_the_update_back()
    {
        // A development build or the verification harness runs from the repository, which the
        // apply step never touches.
        Assert.True(
            StartupUpdate.ShouldApply(
                updatePending: true,
                1,
                installed,
                [(1, installed), (2, @"C:\Code\Centaur\src\Centaur.App\bin\Debug\Centaur.App.exe")]
            )
        );
    }

    [Fact]
    public void A_process_whose_path_cannot_be_read_holds_the_update_back()
    {
        // Not knowing where it runs from is not knowing it is safe to kill.
        Assert.False(
            StartupUpdate.ShouldApply(
                updatePending: true,
                1,
                installed,
                [(1, installed), (2, null)]
            )
        );
    }
}
