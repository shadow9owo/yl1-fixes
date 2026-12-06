using System;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: mini-stories that should appear after studying, after an exam or after an event never show up.
    // That includes all three of Dad's letters ("Una carta de Papá" I-III, the last one pays $100,000).
    //
    // MiniHistorias.CheckKeyPoint(key) gives up at once unless the player is walking or idle:
    //
    //     if (player == null || (player.currentStateEnum != PS_Walk && player.currentStateEnum != PS_Idle) || ...) return;
    //
    //  - AfterEstudiar / AfterExamen are raised in PlayerExitHouseState.OnExitState, i.e. on the way back
    //    in from school. ChangeState sets currentStateEnum to the NEW state (PS_EnterHouse) before it calls
    //    OnExitState, so the player is never walking or idle there and the check always fails.
    //  - AfterEvento is never raised anywhere.
    //
    // Fix: remember these key points and raise them once you're home and free:
    //
    //     private int deferredKeyPoint;                       // new: key + 1, 0 = none
    //
    //     public void CheckKeyPoint(KeyPoint key, object data = null, bool force = false)
    //     {
    //         if (DeferIfBusy(key)) return;                    // new
    //         ...
    //     }
    //
    //     private bool DeferIfBusy(KeyPoint key)              // new
    //     {
    //         if (key != AfterEvento && key != AfterEstudiar && key != AfterExamen) return false;
    //         if (IsPlayerFreeAtHome()) return false;
    //         deferredKeyPoint = (int)key + 1;
    //         return true;
    //     }
    //
    //     public void Update()
    //     {
    //         RaiseDeferredKeyPoint();                         // new
    //         ...
    //     }
    //
    //     private void RaiseDeferredKeyPoint()                // new
    //     {
    //         if (deferredKeyPoint == 0 || isMinihistoriaActive || !IsPlayerFreeAtHome()) return;
    //         if (Engine.Get().IsPlayerVideoInProgress() || Engine.Get().IsManualVideoInProgress()) return;
    //         int key = deferredKeyPoint - 1;
    //         deferredKeyPoint = 0;
    //         CheckKeyPoint((KeyPoint)key, null, false);
    //     }
    //
    //     private static bool IsPlayerFreeAtHome()            // new
    //     {
    //         if (Game.instance.loading || !Loader.IsInHouse()) return false;
    //         PlayerStateManager[] players = Game.instance.player;
    //         if (players == null || players.Length == 0) return false;
    //         PlayerStateManager p = players[0];
    //         if (p == null) return false;
    //         return p.currentStateEnum == PS_Walk || p.currentStateEnum == PS_Idle;
    //     }
    //
    // and, at the start of Events.PlayerAssistedToEvent (called when an event scene starts):
    //
    //     Engine.Get().miniHistorias.CheckKeyPoint(KeyPoint.AfterEvento, null, false);   // new: deferred until home
    //
    // The stories keep all their own conditions (house, views, parent answer, chance), so this only lets
    // the game check them at all. A deferred key point is not saved: quitting at an event loses it.
    public class MiniStoryKeyPointFix : IFix
    {
        private const string DeferredFieldName = "deferredKeyPoint";

        public string Name
        {
            get { return "Mini-stories after school, exams and events (Dad's letters) show up"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition miniType = CecilHelpers.FindType(module, "MiniHistorias");
            foreach (FieldDefinition field in miniType.Fields)
            {
                if (field.Name == DeferredFieldName)
                {
                    return false;
                }
            }

            TypeDefinition keyPointType = CecilHelpers.FindNestedType(miniType, "KeyPoint");
            int afterEvento = CecilHelpers.GetEnumValue(keyPointType, "AfterEvento");
            int afterEstudiar = CecilHelpers.GetEnumValue(keyPointType, "AfterEstudiar");
            int afterExamen = CecilHelpers.GetEnumValue(keyPointType, "AfterExamen");

            MethodDefinition checkKeyPoint = CecilHelpers.FindMethod(miniType, "CheckKeyPoint", "KeyPoint", "Object", "Boolean");
            MethodDefinition update = CecilHelpers.FindMethod(miniType, "Update");

            FieldDefinition deferred = new FieldDefinition(DeferredFieldName, FieldAttributes.Private, module.TypeSystem.Int32);
            miniType.Fields.Add(deferred);

            MethodDefinition isFree = CreateIsPlayerFreeAtHome(module, checkKeyPoint);
            miniType.Methods.Add(isFree);
            MethodDefinition deferIfBusy = CreateDeferIfBusy(module, keyPointType, deferred, isFree, afterEvento, afterEstudiar, afterExamen);
            miniType.Methods.Add(deferIfBusy);
            MethodDefinition raise = CreateRaiseDeferred(module, miniType, deferred, isFree, checkKeyPoint);
            miniType.Methods.Add(raise);

            // CheckKeyPoint:  if (DeferIfBusy(key)) return;
            ILProcessor il = checkKeyPoint.Body.GetILProcessor();
            Instruction first = checkKeyPoint.Body.Instructions[0];
            CecilHelpers.InsertBefore(il, first,
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldarg_1),
                il.Create(OpCodes.Call, deferIfBusy),
                il.Create(OpCodes.Brfalse, first),
                il.Create(OpCodes.Ret));

            // Update:  RaiseDeferredKeyPoint();
            il = update.Body.GetILProcessor();
            first = update.Body.Instructions[0];
            CecilHelpers.InsertBefore(il, first,
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Call, raise));

            // Events.PlayerAssistedToEvent:  Engine.Get().miniHistorias.CheckKeyPoint(AfterEvento, null, false);
            TypeDefinition engineType = CecilHelpers.FindType(module, "Engine");
            MethodDefinition engineGet = CecilHelpers.FindMethod(engineType, "Get");
            FieldDefinition miniField = CecilHelpers.FindField(engineType, "miniHistorias");
            MethodDefinition assisted = CecilHelpers.FindMethod(CecilHelpers.FindType(module, "Events"), "PlayerAssistedToEvent", "Int32");
            il = assisted.Body.GetILProcessor();
            first = assisted.Body.Instructions[0];
            CecilHelpers.InsertBefore(il, first,
                il.Create(OpCodes.Call, engineGet),
                il.Create(OpCodes.Ldfld, miniField),
                il.Create(OpCodes.Ldc_I4, afterEvento),
                il.Create(OpCodes.Ldnull),
                il.Create(OpCodes.Ldc_I4_0),
                il.Create(OpCodes.Callvirt, checkKeyPoint));

            return true;
        }

        private static MethodDefinition CreateIsPlayerFreeAtHome(ModuleDefinition module, MethodDefinition checkKeyPoint)
        {
            TypeDefinition gameType = CecilHelpers.FindType(module, "Game");
            TypeDefinition psmType = CecilHelpers.FindType(module, "PlayerStateManager");
            TypeDefinition statesType = CecilHelpers.FindType(module, "EPlayerStates");
            MethodDefinition getInstance = CecilHelpers.FindMethod(gameType, "get_instance");
            FieldDefinition loading = CecilHelpers.FindField(gameType, "loading");
            FieldDefinition players = CecilHelpers.FindField(gameType, "player");
            FieldDefinition state = CecilHelpers.FindField(psmType, "currentStateEnum");
            MethodDefinition isInHouse = CecilHelpers.FindMethod(module, "Loader", "IsInHouse");
            // UnityEngine.Object == null, as CheckKeyPoint itself does it
            MethodReference unityEquals = CecilHelpers.FindCalledMethod(checkKeyPoint, "op_Equality");
            int walk = CecilHelpers.GetEnumValue(statesType, "PS_Walk");
            int idle = CecilHelpers.GetEnumValue(statesType, "PS_Idle");

            MethodDefinition method = new MethodDefinition("IsPlayerFreeAtHome",
                MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
            VariableDefinition arr = new VariableDefinition(players.FieldType);
            VariableDefinition p = new VariableDefinition(psmType);
            method.Body.Variables.Add(arr);
            method.Body.Variables.Add(p);
            method.Body.InitLocals = true;

            ILProcessor il = method.Body.GetILProcessor();
            Instruction no = il.Create(OpCodes.Ldc_I4_0);
            Instruction yes = il.Create(OpCodes.Ldc_I4_1);

            // if (Game.instance.loading || !Loader.IsInHouse()) return false;
            il.Append(il.Create(OpCodes.Call, getInstance));
            il.Append(il.Create(OpCodes.Ldfld, loading));
            il.Append(il.Create(OpCodes.Brtrue, no));
            il.Append(il.Create(OpCodes.Call, isInHouse));
            il.Append(il.Create(OpCodes.Brfalse, no));

            // players = Game.instance.player; if (players == null || players.Length == 0) return false;
            il.Append(il.Create(OpCodes.Call, getInstance));
            il.Append(il.Create(OpCodes.Ldfld, players));
            il.Append(il.Create(OpCodes.Stloc, arr));
            il.Append(il.Create(OpCodes.Ldloc, arr));
            il.Append(il.Create(OpCodes.Brfalse, no));
            il.Append(il.Create(OpCodes.Ldloc, arr));
            il.Append(il.Create(OpCodes.Ldlen));
            il.Append(il.Create(OpCodes.Conv_I4));
            il.Append(il.Create(OpCodes.Brfalse, no));

            // p = players[0]; if (p == null) return false;
            il.Append(il.Create(OpCodes.Ldloc, arr));
            il.Append(il.Create(OpCodes.Ldc_I4_0));
            il.Append(il.Create(OpCodes.Ldelem_Ref));
            il.Append(il.Create(OpCodes.Stloc, p));
            il.Append(il.Create(OpCodes.Ldloc, p));
            il.Append(il.Create(OpCodes.Ldnull));
            il.Append(il.Create(OpCodes.Call, unityEquals));
            il.Append(il.Create(OpCodes.Brtrue, no));

            // return p.currentStateEnum == PS_Walk || p.currentStateEnum == PS_Idle;
            il.Append(il.Create(OpCodes.Ldloc, p));
            il.Append(il.Create(OpCodes.Ldfld, state));
            il.Append(il.Create(OpCodes.Ldc_I4, walk));
            il.Append(il.Create(OpCodes.Beq, yes));
            il.Append(il.Create(OpCodes.Ldloc, p));
            il.Append(il.Create(OpCodes.Ldfld, state));
            il.Append(il.Create(OpCodes.Ldc_I4, idle));
            il.Append(il.Create(OpCodes.Beq, yes));
            il.Append(no);
            il.Append(il.Create(OpCodes.Ret));
            il.Append(yes);
            il.Append(il.Create(OpCodes.Ret));
            return method;
        }

        private static MethodDefinition CreateDeferIfBusy(ModuleDefinition module, TypeDefinition keyPointType, FieldDefinition deferred,
            MethodDefinition isFree, int afterEvento, int afterEstudiar, int afterExamen)
        {
            MethodDefinition method = new MethodDefinition("DeferIfBusy",
                MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
            method.Parameters.Add(new ParameterDefinition("key", ParameterAttributes.None, keyPointType));

            ILProcessor il = method.Body.GetILProcessor();
            Instruction returnFalse = il.Create(OpCodes.Ldc_I4_0);
            Instruction deferrable = il.Create(OpCodes.Call, isFree);

            // if (key != AfterEvento && key != AfterEstudiar && key != AfterExamen) return false;
            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Ldc_I4, afterEvento));
            il.Append(il.Create(OpCodes.Beq, deferrable));
            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Ldc_I4, afterEstudiar));
            il.Append(il.Create(OpCodes.Beq, deferrable));
            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Ldc_I4, afterExamen));
            il.Append(il.Create(OpCodes.Bne_Un, returnFalse));

            // if (IsPlayerFreeAtHome()) return false;
            il.Append(deferrable);
            il.Append(il.Create(OpCodes.Brtrue, returnFalse));

            // deferredKeyPoint = (int)key + 1; return true;
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Ldc_I4_1));
            il.Append(il.Create(OpCodes.Add));
            il.Append(il.Create(OpCodes.Stfld, deferred));
            il.Append(il.Create(OpCodes.Ldc_I4_1));
            il.Append(il.Create(OpCodes.Ret));

            il.Append(returnFalse);
            il.Append(il.Create(OpCodes.Ret));
            return method;
        }

        private static MethodDefinition CreateRaiseDeferred(ModuleDefinition module, TypeDefinition miniType, FieldDefinition deferred,
            MethodDefinition isFree, MethodDefinition checkKeyPoint)
        {
            TypeDefinition engineType = CecilHelpers.FindType(module, "Engine");
            MethodDefinition engineGet = CecilHelpers.FindMethod(engineType, "Get");
            MethodDefinition playerVideo = CecilHelpers.FindMethod(engineType, "IsPlayerVideoInProgress");
            MethodDefinition manualVideo = CecilHelpers.FindMethod(engineType, "IsManualVideoInProgress");
            FieldDefinition showing = CecilHelpers.FindField(miniType, "isMinihistoriaActive");

            MethodDefinition method = new MethodDefinition("RaiseDeferredKeyPoint",
                MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
            VariableDefinition key = new VariableDefinition(module.TypeSystem.Int32);
            method.Body.Variables.Add(key);
            method.Body.InitLocals = true;

            ILProcessor il = method.Body.GetILProcessor();
            Instruction end = il.Create(OpCodes.Ret);

            // if (deferredKeyPoint == 0 || isMinihistoriaActive || !IsPlayerFreeAtHome()) return;
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, deferred));
            il.Append(il.Create(OpCodes.Brfalse, end));
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, showing));
            il.Append(il.Create(OpCodes.Brtrue, end));
            il.Append(il.Create(OpCodes.Call, isFree));
            il.Append(il.Create(OpCodes.Brfalse, end));

            // if (Engine.Get().IsPlayerVideoInProgress() || Engine.Get().IsManualVideoInProgress()) return;
            il.Append(il.Create(OpCodes.Call, engineGet));
            il.Append(il.Create(OpCodes.Callvirt, playerVideo));
            il.Append(il.Create(OpCodes.Brtrue, end));
            il.Append(il.Create(OpCodes.Call, engineGet));
            il.Append(il.Create(OpCodes.Callvirt, manualVideo));
            il.Append(il.Create(OpCodes.Brtrue, end));

            // int key = deferredKeyPoint - 1; deferredKeyPoint = 0;
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, deferred));
            il.Append(il.Create(OpCodes.Ldc_I4_1));
            il.Append(il.Create(OpCodes.Sub));
            il.Append(il.Create(OpCodes.Stloc, key));
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldc_I4_0));
            il.Append(il.Create(OpCodes.Stfld, deferred));

            // CheckKeyPoint((KeyPoint)key, null, false);
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldloc, key));
            il.Append(il.Create(OpCodes.Ldnull));
            il.Append(il.Create(OpCodes.Ldc_I4_0));
            il.Append(il.Create(OpCodes.Call, checkKeyPoint));
            il.Append(end);
            return method;
        }
    }
}
