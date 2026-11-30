using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Mono.Collections.Generic;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: a collaborator gets stuck (with a "flame eyes" bubble) if you use the computer they were
    // about to edit their video on.
    //
    // After recording, the collaborator's video is in the Editing state and they get a "create video"
    // order to go to a free computer. If you sit down at that computer first, their walk is cancelled
    // but the order stays queued. When the computer is free again, AI_Colaborator.NewAction does:
    //
    //     if (videoMaker.status == VideoMaker.EState.Editing)
    //     {
    //         if (<free computer>)
    //         {
    //             if (!manager.IsOrderEnqueued(OA_CreateVideo)) { ...CreateVideo...; return; }
    //             if (manager.currentAction != EPlayerActions.PA_None) return;
    //             // order queued but standing idle: nothing happens, forever
    //         }
    //     }
    //
    // The Recording branch right below already handles this case by calling CreateVideo again.
    //
    // Fix: do the same for Editing:
    //
    //             if (manager.currentAction != EPlayerActions.PA_None) return;
    //             manager.CreateVideo(manager.youtuberID);     // new
    //             return;                                      // new
    public class CollaboratorEditingFix : IFix
    {
        public string Name
        {
            get { return "Collaborators don't get stuck after you use their computer"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            MethodDefinition method = CecilHelpers.FindMethod(module, "AI_Colaborator", "NewAction");
            method.Body.SimplifyMacros();
            Collection<Instruction> code = method.Body.Instructions;

            // The editing branch starts where the free computer is checked for rendering/uploading.
            int editingStart = IndexOfCall(code, 0, "IsComputerRenderingOrUploading");

            // "No order queued yet": ...; ldfld youtuberID; callvirt CreateVideo; pop; ret
            int createVideoIndex = IndexOfCall(code, editingStart, "CreateVideo");
            FieldReference manager = (FieldReference)code[createVideoIndex - 2].Operand;
            FieldReference youtuberID = (FieldReference)code[createVideoIndex - 1].Operand;
            MethodReference createVideo = (MethodReference)code[createVideoIndex].Operand;
            if (manager.Name != "manager" || youtuberID.Name != "youtuberID")
            {
                throw new Exception("AI_Colaborator.NewAction: editing branch looks different than expected");
            }

            // "Doing something? return": callvirt get_currentAction;  brfalse <skip>;  ret
            int currentActionIndex = IndexOfCall(code, createVideoIndex, "get_currentAction");
            Instruction whenIdle = code[currentActionIndex + 1];
            Instruction returnWhenBusy = code[currentActionIndex + 2];
            if (whenIdle.OpCode != OpCodes.Brfalse || returnWhenBusy.OpCode != OpCodes.Ret)
            {
                throw new Exception("AI_Colaborator.NewAction: currentAction check looks different than expected");
            }

            if (IsAlreadyApplied((Instruction)whenIdle.Operand))
            {
                method.Body.OptimizeMacros();
                return false;
            }

            // New block after the "return when busy", reached only through the idle branch:
            //     manager.CreateVideo(manager.youtuberID);
            //     return;
            ILProcessor il = method.Body.GetILProcessor();
            Instruction retryCreateVideo = il.Create(OpCodes.Ldarg_0);
            CecilHelpers.InsertAfter(il, returnWhenBusy,
                retryCreateVideo,
                il.Create(OpCodes.Ldfld, manager),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, manager),
                il.Create(OpCodes.Ldfld, youtuberID),
                il.Create(OpCodes.Callvirt, createVideo),
                il.Create(OpCodes.Pop),
                il.Create(OpCodes.Ret));

            whenIdle.Operand = retryCreateVideo;

            method.Body.OptimizeMacros();
            return true;
        }

        // Already applied if the idle branch jumps straight into a CreateVideo call followed by return.
        private static bool IsAlreadyApplied(Instruction idleTarget)
        {
            Instruction instruction = idleTarget;
            for (int i = 0; i < 6 && instruction != null; i++)
            {
                if (CecilHelpers.IsCall(instruction, "CreateVideo"))
                {
                    return true;
                }
                instruction = instruction.Next;
            }
            return false;
        }

        private static int IndexOfCall(Collection<Instruction> code, int startIndex, string methodName)
        {
            for (int i = startIndex; i < code.Count; i++)
            {
                if (CecilHelpers.IsCall(code[i], methodName))
                {
                    return i;
                }
            }
            throw new Exception("AI_Colaborator.NewAction: call to " + methodName + " not found");
        }
    }
}
