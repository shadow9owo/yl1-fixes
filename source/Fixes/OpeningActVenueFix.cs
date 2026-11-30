using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: opening-act gigs never use venue 3.
    //
    // StoryEventConcert.AcceptStory assigns the same venue in both ranking branches:
    //
    //     else if (ranking < maxRankingMid)   type = Concierto2;   // should be Concierto3
    //     else if (ranking < maxRankingSmall) type = Concierto2;
    //
    // Fix: top-10 organizers book the player into venue 3 (Concierto3).
    public class OpeningActVenueFix : IFix
    {
        public string Name
        {
            get { return "Opening-act gigs use venue 3"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition eventType = CecilHelpers.FindNestedType(CecilHelpers.FindType(module, "EventDAO"), "EType");
            int venue2 = CecilHelpers.GetEnumValue(eventType, "Concierto2");
            int venue3 = CecilHelpers.GetEnumValue(eventType, "Concierto3");

            MethodDefinition method = CecilHelpers.FindMethod(module, "StoryEventConcert", "AcceptStory");
            method.Body.SimplifyMacros();

            Instruction topTenVenue = FindVenueForTopTen(method);
            int currentVenue = (int)topTenVenue.Operand;

            bool changed = false;
            if (currentVenue == venue2)
            {
                topTenVenue.Operand = venue3;
                changed = true;
            }
            else if (currentVenue != venue3)
            {
                throw new Exception("AcceptStory: unexpected venue value " + currentVenue);
            }

            method.Body.OptimizeMacros();
            return changed;
        }

        // The branch is "if (ranking < maxRankingMid) { type = <venue>; }".
        // Returns the first int constant after maxRankingMid is loaded, which is that <venue>.
        private static Instruction FindVenueForTopTen(MethodDefinition method)
        {
            bool afterMidCheck = false;
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (CecilHelpers.IsFieldLoad(instruction, "maxRankingMid"))
                {
                    afterMidCheck = true;
                }
                else if (afterMidCheck && instruction.OpCode == OpCodes.Ldc_I4)
                {
                    return instruction;
                }
            }
            throw new Exception("AcceptStory: maxRankingMid branch not found");
        }
    }
}
