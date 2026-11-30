using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace YoutubersLifeFixes.Fixes
{
    /// <summary>
    /// Bug: StoryEventConcert.AcceptStory assigns the same venue in both ranking branches:
    ///
    ///     else if (ranking &lt; maxRankingMid)   type = Concierto2;   // should be Concierto3
    ///     else if (ranking &lt; maxRankingSmall) type = Concierto2;
    ///
    /// Fix: top-10 organizers book the player into venue 3 (Concierto3).
    /// </summary>
    public class OpeningActVenueFix : IFix
    {
        public string Name
        {
            get { return "Opening-act gigs use venue 3"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition eventType = null;
            foreach (TypeDefinition nested in module.GetType("EventDAO").NestedTypes)
            {
                if (nested.Name == "EType")
                {
                    eventType = nested;
                }
            }
            if (eventType == null)
            {
                throw new Exception("EventDAO.EType not found");
            }

            int concierto2 = CecilHelpers.GetEnumValue(eventType, "Concierto2");
            int concierto3 = CecilHelpers.GetEnumValue(eventType, "Concierto3");

            MethodDefinition method = CecilHelpers.GetMethod(module, "StoryEventConcert", "AcceptStory");
            method.Body.SimplifyMacros();

            Instruction assignedVenue = FindVenueAssignedForTopTen(method);
            int currentVenue = (int)assignedVenue.Operand;

            bool changed;
            if (currentVenue == concierto2)
            {
                assignedVenue.Operand = concierto3;
                changed = true;
            }
            else if (currentVenue == concierto3)
            {
                changed = false;
            }
            else
            {
                throw new Exception("AcceptStory: unexpected venue value " + currentVenue);
            }

            method.Body.OptimizeMacros();
            return changed;
        }

        // The branch is `if (ranking < maxRankingMid) { type = <venue>; }`.
        // The first int constant after the maxRankingMid load is that <venue>.
        private static Instruction FindVenueAssignedForTopTen(MethodDefinition method)
        {
            bool foundMidCheck = false;
            foreach (Instruction instruction in method.Body.Instructions)
            {
                FieldReference field = instruction.Operand as FieldReference;
                if (field != null && field.Name == "maxRankingMid")
                {
                    foundMidCheck = true;
                    continue;
                }

                if (foundMidCheck && instruction.OpCode == OpCodes.Ldc_I4)
                {
                    return instruction;
                }
            }
            throw new Exception("AcceptStory: maxRankingMid branch not found");
        }
    }
}
