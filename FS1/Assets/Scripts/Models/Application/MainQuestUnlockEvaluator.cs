using FS1.Cms;
using FS1.Models;
using FS1.Network;

namespace FS1.Models.Application
{
    // MainQuest unlock evaluator. The gate opens once main-quest progress reaches the row's
    // threshold:
    //   unlocked = curNo > ConditionValue1
    //          OR (curNo == ConditionValue1 AND (int)curState >= ConditionValue2)
    // curNo / curState come from the live ITrackStore.MainQuest. Before the first server
    // TrackStatus (MainQuest == null) every MainQuest unlock is locked (fail-closed). State is
    // compared against ConditionValue2 via the EQuestState underlying byte (Ready=0 .. Rewarded=3).
    public sealed class MainQuestUnlockEvaluator : IUnlockEvaluator
    {
        private readonly ITrackStore trackStore;

        public MainQuestUnlockEvaluator(ITrackStore trackStore)
        {
            this.trackStore = trackStore;
        }

        public EUnlockType Type => EUnlockType.MainQuest;

        public bool IsUnlocked(CmsUnlockRow row)
        {
            MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                return false;
            }

            int curNo = mq.No.Value;
            if (curNo > row.ConditionValue1)
            {
                return true;
            }
            return curNo == row.ConditionValue1 && (int)mq.State >= row.ConditionValue2;
        }
    }
}
