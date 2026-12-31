using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Session;
using App.Platform.Sim;

namespace App.Tests.Simulation;

public class SessionPowerTests
{
    private static readonly Guid Balanced = new("51000000-0000-4000-8000-000000000001");
    private static readonly Guid Fast = new("51000000-0000-4000-8000-000000000002");

    private static (SessionPower Power, SimPlatform Pc, SimWorld World) Rig()
    {
        var world = new SimWorld(TimeProvider.System);
        var pc = (SimPlatform)SimPlatform.Create(world).Power;
        return (new SessionPower(pc, NullLog.Instance), pc, world);
    }

    [Fact]
    public void A_limit_runs_the_session_on_a_copy_of_the_plan_in_use_and_the_user_still_sees_their_own_plan()
    {
        var (power, pc, _) = Rig();
        Assert.Equal(100, power.Limit);
        Assert.True(power.SetLimit(70));
        Assert.Equal((Balanced, 70), pc.LimitedTo);
        Assert.Equal(PowerLimit.Plan, pc.ActivePlan);
        // The copy is ours and is not offered as a plan to choose.
        Assert.Equal(Balanced, power.Plan);
        Assert.Equal(3, power.Plans().Count);
        Assert.DoesNotContain(power.Plans(), p => p.Id == PowerLimit.Plan);
        Assert.Equal(70, power.Limit);
    }

    [Fact]
    public void Another_plan_keeps_the_limit_and_the_limit_off_leaves_that_plan_in_use()
    {
        var (power, pc, _) = Rig();
        Assert.True(power.SetLimit(60));
        Assert.True(power.Choose(Fast));
        Assert.Equal((Fast, 60), pc.LimitedTo);
        Assert.Equal(Fast, power.Plan);

        Assert.True(power.SetLimit(100));
        Assert.Equal(Fast, pc.ActivePlan);
        Assert.Null(pc.LimitedTo);
        Assert.Equal(100, power.Limit);
    }

    [Theory]
    [InlineData(0), InlineData(10), InlineData(49), InlineData(55), InlineData(101), InlineData(-50), InlineData(int.MaxValue)]
    public void Only_the_six_steps_are_taken(int percent)
    {
        var (power, pc, _) = Rig();
        Assert.False(power.SetLimit(percent));
        Assert.Equal(Balanced, pc.ActivePlan);
        Assert.Null(pc.LimitedTo);
    }

    [Fact]
    public void The_copy_itself_and_a_plan_this_pc_does_not_have_cannot_be_chosen()
    {
        var (power, pc, _) = Rig();
        Assert.True(power.SetLimit(80));
        Assert.False(power.Choose(PowerLimit.Plan));
        Assert.False(power.Choose(Guid.NewGuid()));
        Assert.Equal((Balanced, 80), pc.LimitedTo);
    }

    [Fact]
    public void A_pc_that_refuses_keeps_its_plan_and_says_so()
    {
        var (power, pc, world) = Rig();
        world.PowerRefuses = true;
        Assert.False(power.SetLimit(70));
        Assert.Equal(100, power.Limit);
        Assert.Equal(Balanced, pc.ActivePlan);
    }

    [Fact]
    public void When_the_session_is_over_the_copy_is_gone()
    {
        var (power, pc, _) = Rig();
        Assert.True(power.SetLimit(50));
        // The snapshot puts the plan from before back; that is not this class's work.
        pc.SetActivePlan(Balanced);
        power.SessionEnded();
        Assert.Null(pc.LimitedTo);
        Assert.Equal(100, power.Limit);
        Assert.Equal(Balanced, power.Plan);
    }

    [Fact]
    public void A_copy_left_active_by_a_run_that_died_gives_way_to_a_plan_of_the_pc()
    {
        var (power, pc, _) = Rig();
        Assert.True(power.SetLimit(50));
        // A new run of the program knows nothing of it, and no snapshot is left to restore from.
        var next = new SessionPower(pc, NullLog.Instance);
        next.CleanUp(restoreOwed: false);
        Assert.NotEqual(PowerLimit.Plan, pc.ActivePlan);
        Assert.Contains(next.Plans(), p => p.Id == pc.ActivePlan);
        Assert.Null(pc.LimitedTo);
    }

    [Fact]
    public void While_a_restore_is_still_owed_the_active_plan_is_left_to_it()
    {
        var (power, pc, _) = Rig();
        Assert.True(power.SetLimit(50));
        new SessionPower(pc, NullLog.Instance).CleanUp(restoreOwed: true);
        Assert.Equal(PowerLimit.Plan, pc.ActivePlan);
        Assert.Equal((Balanced, 50), pc.LimitedTo);
    }
}
