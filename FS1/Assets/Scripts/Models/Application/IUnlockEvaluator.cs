using FS1.Cms;

namespace FS1.Models.Application
{
    // Per-EUnlockType unlock predicate. Register one impl per type in ProjectLifetimeScope;
    // UnlockService dispatches a CmsUnlockRow to the evaluator whose Type matches the row's
    // UnlockType. Adding a new unlock type (e.g. UserLevel) is one new evaluator + one
    // registration — no consumer edits (extensibility seam).
    public interface IUnlockEvaluator
    {
        EUnlockType Type { get; }

        // True when this row's unlock condition is satisfied. The row's UnlockType is guaranteed
        // to equal Type — UnlockService only routes matching rows here.
        bool IsUnlocked(CmsUnlockRow row);
    }
}
