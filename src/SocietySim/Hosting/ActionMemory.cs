namespace SocietySim.Hosting;

/// <summary>
/// Which outcomes of their actions people remember: "all", only the "failed" ones, or "none". What somebody finds out by testing
/// is always remembered. Holds for the whole world, for outcomes from now on.
/// </summary>
public sealed record ActionMemoryRule(long Revision, string Mode);

public sealed partial class EngineSession
{
    public bool SetActionMemory(ActionMemoryRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        return RecordApplied(Decisions.SetActionMemory(rule), CurrentMaxTick(), "behavior", "actionMemory", referenceId: rule.Mode);
    }
}

internal sealed partial class Behavior
{
    // Null until the host sets it, so other worlds keep their saves unchanged.
    private ActionMemoryRule? actionMemory;

    internal bool SetActionMemory(ActionMemoryRule rule)
    {
        if (rule == actionMemory) return false;
        CheckActionMemory(rule);
        Require(rule.Revision == (actionMemory?.Revision ?? 0) + 1, "Expected next action memory revision.");
        actionMemory = rule;
        return true;
    }

    private void RestoreActionMemory(ActionMemoryRule? saved)
    {
        if (saved != null) CheckActionMemory(saved);
        actionMemory = saved;
    }

    private static void CheckActionMemory(ActionMemoryRule rule) =>
        Require(rule.Revision > 0 && rule.Mode is "all" or "failed" or "none", "Invalid action memory revision or mode.");

    private bool Remembers(bool success) => actionMemory?.Mode switch
    {
        "none" => false,
        "failed" => !success,
        _ => true
    };
}
