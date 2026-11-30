using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Mono.Collections.Generic;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: a booked event that came due while you were away (at a party, show, event...) still sends you
    // there when you get home - however late, and for its full length.
    //
    // Events.Update skips due events while you're away, which is fine. But once you're home it does
    //
    //     if (nextEvent.Payed == 1 && nextEvent.Assisted == 0) letsParty(nextEvent);
    //
    // with no check whether the event is already over, and InitParty then gives you its full duration
    // (e.g. 16 hours for a disco). Missed events chain into each other this way, and jobs linked to
    // them sit "in progress" until their own timeout.
    //
    // Fix: if the whole event is already over, cancel it with the game's own PlayerCancelledEvent
    // (linked jobs then close straight away) and tell the story it was missed:
    //
    //     if (SkipIfAlreadyOver(nextEvent)) return;          // new
    //     letsParty(nextEvent);
    //
    //     private bool SkipIfAlreadyOver(DAO.Event evt)      // new
    //     {
    //         if (evt.Is_game != 0) return false;   // you perform (own/story concerts, gigs, presentations...): go late as before
    //         Event_data data = EventDAO.GetEventData((int)evt.Id_event);
    //         if (data == null) return false;
    //         if (evt.Day + data.Time / 24f >= Engine.Get().current_day) return false;   // still running
    //         PlayerCancelledEvent((int)evt.Id);
    //         Engine.Get().narrativa.OnEventNotGoingEvent(false);                       // missed, not attended
    //         return true;
    //     }
    //
    // Every event lasts at least 3 hours, so a normal on-time event is never skipped.
    // Events where you perform (Is_game != 0) are never skipped: story steps such as the house 5 festival
    // only move on from the concert's result, so cancelling one could block the story.
    // A DLL patched with the first version of this fix (without that check) is upgraded.
    public class OverdueEventFix : IFix
    {
        private const string SkipMethodName = "SkipIfAlreadyOver";

        public string Name
        {
            get { return "Events that ended while you were away are skipped"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition eventsType = CecilHelpers.FindType(module, "Events");
            MethodReference getIsGame = module.ImportReference(
                CecilHelpers.FindMethod(CecilHelpers.FindReferencedType(module, "DAO.Event"), "get_Is_game"));

            foreach (MethodDefinition existing in eventsType.Methods)
            {
                if (existing.Name == SkipMethodName)
                {
                    // Already patched. Upgrade the first version, which lacked the Is_game check.
                    if (CecilHelpers.ContainsCall(existing, "get_Is_game"))
                    {
                        return false;
                    }
                    InsertPerformerCheck(existing, getIsGame);
                    return true;
                }
            }

            MethodDefinition skipMethod = CreateSkipIfAlreadyOver(module, eventsType);
            InsertPerformerCheck(skipMethod, getIsGame);
            eventsType.Methods.Add(skipMethod);
            InsertCheckBeforeLetsParty(CecilHelpers.FindMethod(module, "Events", "Update"), skipMethod);
            return true;
        }

        // Inserts at the start of SkipIfAlreadyOver:  if (evt.Is_game != 0) return false;
        private static void InsertPerformerCheck(MethodDefinition skipMethod, MethodReference getIsGame)
        {
            ILProcessor il = skipMethod.Body.GetILProcessor();
            Instruction first = skipMethod.Body.Instructions[0];
            CecilHelpers.InsertBefore(il, first,
                il.Create(OpCodes.Ldarg_1),
                il.Create(OpCodes.Callvirt, getIsGame),
                il.Create(OpCodes.Brfalse, first),
                il.Create(OpCodes.Ldc_I4_0),
                il.Create(OpCodes.Ret));
        }

        // In Update:  ldarg.0; ldloc.0; ldfld nextEvent; call letsParty; ret
        // becomes:    ldarg.0; ldloc.0; ldfld nextEvent; call SkipIfAlreadyOver; brfalse <letsParty>; ret;
        //             ldarg.0; ldloc.0; ldfld nextEvent; call letsParty; ret
        private static void InsertCheckBeforeLetsParty(MethodDefinition update, MethodDefinition skipMethod)
        {
            update.Body.SimplifyMacros();
            Collection<Instruction> code = update.Body.Instructions;

            int letsPartyIndex = -1;
            for (int i = 0; i < code.Count; i++)
            {
                if (CecilHelpers.IsCall(code[i], "letsParty"))
                {
                    letsPartyIndex = i;
                    break;
                }
            }

            // (SimplifyMacros turns ldarg.0 into "ldarg this", so accept both forms)
            if (letsPartyIndex < 3
                || (code[letsPartyIndex - 3].OpCode != OpCodes.Ldarg_0 && code[letsPartyIndex - 3].OpCode != OpCodes.Ldarg)
                || code[letsPartyIndex - 2].OpCode != OpCodes.Ldloc
                || code[letsPartyIndex - 1].OpCode != OpCodes.Ldfld)
            {
                throw new Exception("Events.Update: letsParty(nextEvent) call looks different than expected");
            }

            Instruction letsPartyStart = code[letsPartyIndex - 3];
            VariableDefinition closure = (VariableDefinition)code[letsPartyIndex - 2].Operand;
            FieldReference nextEvent = (FieldReference)code[letsPartyIndex - 1].Operand;

            ILProcessor il = update.Body.GetILProcessor();
            CecilHelpers.InsertBefore(il, letsPartyStart,
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldloc, closure),
                il.Create(OpCodes.Ldfld, nextEvent),
                il.Create(OpCodes.Call, skipMethod),
                il.Create(OpCodes.Brfalse, letsPartyStart),
                il.Create(OpCodes.Ret));

            update.Body.OptimizeMacros();
        }

        private static MethodDefinition CreateSkipIfAlreadyOver(ModuleDefinition module, TypeDefinition eventsType)
        {
            TypeDefinition eventType = CecilHelpers.FindReferencedType(module, "DAO.Event");
            TypeDefinition eventDataType = CecilHelpers.FindReferencedType(module, "DAO.Event_data");
            TypeDefinition engineType = CecilHelpers.FindType(module, "Engine");
            TypeDefinition narrativaType = CecilHelpers.FindType(module, "Narrativa");

            MethodReference getIdEvent = module.ImportReference(CecilHelpers.FindMethod(eventType, "get_Id_event"));
            MethodReference getId = module.ImportReference(CecilHelpers.FindMethod(eventType, "get_Id"));
            MethodReference getDay = module.ImportReference(CecilHelpers.FindMethod(eventType, "get_Day"));
            MethodReference getTime = module.ImportReference(CecilHelpers.FindMethod(eventDataType, "get_Time"));
            MethodDefinition getEventData = CecilHelpers.FindMethod(CecilHelpers.FindType(module, "EventDAO"), "GetEventData", "Int32");
            MethodDefinition engineGet = CecilHelpers.FindMethod(engineType, "Get");
            FieldDefinition currentDay = CecilHelpers.FindField(engineType, "current_day");
            FieldDefinition narrativa = CecilHelpers.FindField(engineType, "narrativa");
            MethodDefinition notGoing = CecilHelpers.FindMethod(narrativaType, "OnEventNotGoingEvent", "Boolean");
            MethodDefinition cancelEvent = CecilHelpers.FindMethod(eventsType, "PlayerCancelledEvent", "Int32");

            MethodDefinition method = new MethodDefinition(SkipMethodName,
                MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
            method.Parameters.Add(new ParameterDefinition("evt", ParameterAttributes.None, module.ImportReference(eventType)));
            VariableDefinition data = new VariableDefinition(module.ImportReference(eventDataType));
            method.Body.Variables.Add(data);
            method.Body.InitLocals = true;

            ILProcessor il = method.Body.GetILProcessor();
            Instruction returnFalse = il.Create(OpCodes.Ldc_I4_0);

            // Event_data data = EventDAO.GetEventData((int)evt.Id_event);
            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Callvirt, getIdEvent));
            il.Append(il.Create(OpCodes.Conv_I4));
            il.Append(il.Create(OpCodes.Call, getEventData));
            il.Append(il.Create(OpCodes.Stloc, data));

            // if (data == null) return false;
            il.Append(il.Create(OpCodes.Ldloc, data));
            il.Append(il.Create(OpCodes.Brfalse, returnFalse));

            // if (evt.Day + data.Time / 24f >= Engine.Get().current_day) return false;
            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Callvirt, getDay));
            il.Append(il.Create(OpCodes.Ldloc, data));
            il.Append(il.Create(OpCodes.Callvirt, getTime));
            il.Append(il.Create(OpCodes.Ldc_R4, 24f));
            il.Append(il.Create(OpCodes.Div));
            il.Append(il.Create(OpCodes.Add));
            il.Append(il.Create(OpCodes.Call, engineGet));
            il.Append(il.Create(OpCodes.Ldfld, currentDay));
            il.Append(il.Create(OpCodes.Bge_Un, returnFalse));

            // PlayerCancelledEvent((int)evt.Id);
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Callvirt, getId));
            il.Append(il.Create(OpCodes.Conv_I4));
            il.Append(il.Create(OpCodes.Call, cancelEvent));

            // Engine.Get().narrativa.OnEventNotGoingEvent(false);
            il.Append(il.Create(OpCodes.Call, engineGet));
            il.Append(il.Create(OpCodes.Ldfld, narrativa));
            il.Append(il.Create(OpCodes.Ldc_I4_0));
            il.Append(il.Create(OpCodes.Callvirt, notGoing));

            // return true;
            il.Append(il.Create(OpCodes.Ldc_I4_1));
            il.Append(il.Create(OpCodes.Ret));

            // return false;
            il.Append(returnFalse);
            il.Append(il.Create(OpCodes.Ret));
            return method;
        }
    }
}
