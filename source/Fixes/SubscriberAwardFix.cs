using Mono.Cecil;
using Mono.Cecil.Cil;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: reaching 100k / 1M / 10M subscribers while you're away (at a party, show, event...) loses the
    // play button award ceremony for good.
    //
    // SubscriberTrophies.DailyCheck() runs every new in-game day, wherever you are. When you pass a
    // milestone it marks the plaque as yours, shows the "award achieved" popup and calls
    // events.letsParty(<award ceremony>). But letsParty starts with
    //
    //     if (!Loader.IsInHouse()) return;
    //
    // so when you're away the ceremony is silently skipped. The plaque is already marked as owned,
    // so the check never fires again and the ceremony never happens.
    //
    // Fix: only hand out milestones while you're home. If you're away when the day changes,
    // it tries again the next day (the same thing it already does when an event is scheduled that day):
    //
    //     public static void DailyCheck()
    //     {
    //         if (!Loader.IsInHouse()) return;      // new
    //         ...
    //     }
    public class SubscriberAwardFix : IFix
    {
        public string Name
        {
            get { return "Play button awards wait until you're home"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            MethodDefinition dailyCheck = CecilHelpers.FindMethod(module, "SubscriberTrophies", "DailyCheck");
            Instruction first = dailyCheck.Body.Instructions[0];
            if (CecilHelpers.IsCall(first, "IsInHouse", "Loader"))
            {
                return false;
            }

            MethodDefinition isInHouse = CecilHelpers.FindMethod(module, "Loader", "IsInHouse");

            ILProcessor il = dailyCheck.Body.GetILProcessor();
            CecilHelpers.InsertBefore(il, first,
                // if (!Loader.IsInHouse()) return;
                il.Create(OpCodes.Call, isInHouse),
                il.Create(OpCodes.Brtrue, first),
                il.Create(OpCodes.Ret));

            return true;
        }
    }
}
