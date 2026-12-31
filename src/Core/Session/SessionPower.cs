using App.Core.Diagnostics;
using App.Core.Platform;

namespace App.Core.Session;

/// <summary>
/// What the user chose about power for this session: one of the PC's power plans, and on request a limit on how
/// fast the processor may run. Both last until the session ends, when the snapshot puts the plan from before back.
///
/// The limit is a copy of the chosen plan with Windows' own setting "maximum processor state" lowered. The user's
/// plans are never changed; the copy is made anew for each choice and removed when the session is over.
/// </summary>
public sealed class SessionPower(IPowerController power, ILog log)
{
    /// <summary>The steps offered, in percent. Never lower: below half speed a PC stops being usable, and nothing is gained.</summary>
    public static readonly IReadOnlyList<int> Limits = [100, 90, 80, 70, 60, 50];

    private readonly Lock _gate = new();
    private Guid? _base;

    /// <summary>100 means no limit.</summary>
    public int Limit { get; private set; } = 100;

    /// <summary>The plan the user has in use: with a limit, the one the limited copy was made from.</summary>
    public Guid? Plan
    {
        get { lock (_gate) return Limit < 100 ? _base : power.ActivePlan; }
    }

    /// <summary>The PC's own plans. Our limited copy is not one of them.</summary>
    public IReadOnlyList<PowerPlan> Plans() => [.. power.Plans().Where(p => p.Id != PowerLimit.Plan)];

    public bool Choose(Guid plan)
    {
        lock (_gate)
        {
            if (plan == PowerLimit.Plan || Plans().All(p => p.Id != plan)) return false;
            var ok = Limit < 100 ? power.ActivateLimited(plan, Limit) : power.SetActivePlan(plan);
            if (ok && Limit < 100) _base = plan;
            log.Write(ok ? LogLevel.Info : LogLevel.Warn, "power.plan", ("plan", plan), ("limit", Limit), ("ok", ok));
            return ok;
        }
    }

    public bool SetLimit(int percent)
    {
        if (!Limits.Contains(percent)) return false;
        lock (_gate)
        {
            if (percent == Limit) return true;
            var basePlan = Limit < 100 ? _base : power.ActivePlan;
            if (basePlan is not { } plan || plan == PowerLimit.Plan) return false;
            bool ok;
            if (percent == 100)
            {
                ok = power.SetActivePlan(plan);
                if (ok) power.RemoveLimited();
            }
            else ok = power.ActivateLimited(plan, percent);
            if (ok) (Limit, _base) = (percent, percent == 100 ? null : plan);
            log.Write(ok ? LogLevel.Info : LogLevel.Warn, "power.limit", ("percent", percent), ("plan", plan), ("ok", ok));
            return ok;
        }
    }

    /// <summary>The session is over and its snapshot has put the plan from before back. The limited copy has no use any more.</summary>
    public void SessionEnded()
    {
        lock (_gate)
        {
            (Limit, _base) = (100, null);
            try { power.RemoveLimited(); }
            catch (Exception e) { log.Warn("power.limit-cleanup-failed", ("error", e.Message)); }
        }
    }

    /// <summary>
    /// At the start of the program: a limited copy that is still the active plan, with nothing left that knows
    /// the plan from before, is replaced by the plan Windows calls Balanced. A leftover copy that is not in use is removed.
    /// </summary>
    public void CleanUp(bool restoreOwed)
    {
        try
        {
            if (power.ActivePlan == PowerLimit.Plan && !restoreOwed)
            {
                var other = Plans().FirstOrDefault(p => p.Id == PowerLimit.Balanced) ?? Plans().FirstOrDefault();
                if (other is not null) log.Warn("power.limit-left-active", ("switchedTo", other.Id), ("ok", power.SetActivePlan(other.Id)));
            }
            power.RemoveLimited();
        }
        catch (Exception e) { log.Warn("power.limit-cleanup-failed", ("error", e.Message)); }
    }
}
