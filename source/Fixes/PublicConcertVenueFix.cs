using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: a "perform your song at a public concert" job sometimes books a disco party instead of a concert.
    //
    // StoryEventConcertPublico picks the venue (tipoConcierto) only when the offer is first generated:
    //
    //     if (data.Param2 <= 0)                 // brand-new offer
    //     {
    //         tipoConcierto = EventDAO.EType.Concierto1;
    //         if (ranking < maxRankingSmall) tipoConcierto = EventDAO.EType.Concierto2;
    //     }
    //     else { ... }                          // offer shown again (e.g. after loading a save): not set
    //
    // tipoConcierto starts as EType.Disco (0), so accepting a re-shown offer creates a disco party named
    // after the concert. The job only finishes when that event is attended or 3.5 days after it,
    // so it sits "in progress" and then fails as if the record label offer was refused.
    //
    // Fix: when accepting, pick the venue if it was never set, with the same rule as a new offer:
    //
    //     base.AcceptStory();
    //     if (tipoConcierto == EventDAO.EType.Disco)                                        // new
    //     {
    //         tipoConcierto = EventDAO.EType.Concierto1;
    //         if (YoutuberDAO.GetRanking(YoutuberDAO.GetYoutuber(concert.Id_organizer)) < maxRankingSmall)
    //             tipoConcierto = EventDAO.EType.Concierto2;
    //     }
    public class PublicConcertVenueFix : IFix
    {
        public string Name
        {
            get { return "Public concert jobs book a concert, not a disco"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition storyType = CecilHelpers.FindType(module, "StoryEventConcertPublico");
            MethodDefinition acceptStory = CecilHelpers.FindMethod(module, "StoryEventConcertPublico", "AcceptStory");
            MethodDefinition createStory = CecilHelpers.FindMethod(module, "StoryEventConcertPublico", "CreateStory");

            FieldDefinition venueField = CecilHelpers.FindField(storyType, "tipoConcierto");
            FieldDefinition concertField = CecilHelpers.FindField(storyType, "concert");
            FieldDefinition maxRankingSmall = CecilHelpers.FindField(storyType, "maxRankingSmall");

            foreach (Instruction instruction in acceptStory.Body.Instructions)
            {
                if (instruction.OpCode == OpCodes.Stfld && instruction.Operand == venueField)
                {
                    return false;
                }
            }

            TypeDefinition eventType = CecilHelpers.FindNestedType(CecilHelpers.FindType(module, "EventDAO"), "EType");
            int venue1 = CecilHelpers.GetEnumValue(eventType, "Concierto1");
            int venue2 = CecilHelpers.GetEnumValue(eventType, "Concierto2");

            // Same calls CreateStory uses for the organizer and the ranking.
            MethodReference getIdOrganizer = CecilHelpers.FindCalledMethod(createStory, "get_Id_organizer");
            MethodReference getYoutuber = CecilHelpers.FindCalledMethod(createStory, "GetYoutuber");
            MethodReference getRanking = CecilHelpers.FindCalledMethod(createStory, "GetRanking");

            MethodBody body = acceptStory.Body;
            body.SimplifyMacros();

            // Insert right after "base.AcceptStory();"
            Instruction baseCall = null;
            foreach (Instruction instruction in body.Instructions)
            {
                if (CecilHelpers.IsCall(instruction, "AcceptStory"))
                {
                    baseCall = instruction;
                    break;
                }
            }
            if (baseCall == null)
            {
                throw new Exception("StoryEventConcertPublico.AcceptStory: base.AcceptStory() not found");
            }

            ILProcessor il = body.GetILProcessor();
            Instruction skip = il.Create(OpCodes.Nop);

            CecilHelpers.InsertAfter(il, baseCall,
                // if (tipoConcierto != Disco) skip;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, venueField),
                il.Create(OpCodes.Brtrue, skip),

                // tipoConcierto = Concierto1;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldc_I4, venue1),
                il.Create(OpCodes.Stfld, venueField),

                // if (GetRanking(GetYoutuber(concert.Id_organizer)) >= maxRankingSmall) skip;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, concertField),
                il.Create(OpCodes.Callvirt, getIdOrganizer),
                il.Create(OpCodes.Call, getYoutuber),
                il.Create(OpCodes.Call, getRanking),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, maxRankingSmall),
                il.Create(OpCodes.Bge, skip),

                // tipoConcierto = Concierto2;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldc_I4, venue2),
                il.Create(OpCodes.Stfld, venueField),

                skip);

            body.OptimizeMacros();
            return true;
        }
    }
}
