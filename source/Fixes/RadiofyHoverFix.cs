using Mono.Cecil;
using Mono.Cecil.Cil;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: in Radiofy, hovering a station flashes its Play / Remove buttons, and they can't be clicked.
    //
    // The station's FullSlot object shows the buttons on pointer enter and hides them on pointer exit
    // (UIRadioPrefab.onPointerEnter / onPointerExit, hooked up with an EventTrigger in the prefab).
    // The tile, the station name and the buttons are all children of FullSlot.
    //
    // The game now runs on Unity 2021, whose UI sends the parent an EXIT whenever the mouse moves
    // from one child to another (tile -> name, tile -> Play button), marked "not fully exited",
    // and no enter afterwards. The game hides the buttons on every exit, so they vanish as soon as
    // the mouse moves off the tile. In the original Unity 5 build that exit was never sent.
    //
    // Fix: only hide the buttons when the mouse has really left the station:
    //
    //     public void onPointerExit()
    //     {
    //         if (IsPointerOverStation()) return;        // new: ignore "moved to another child" exits
    //         HideHoverButtons();                         // the original onPointerExit body
    //     }
    //
    //     public bool IsPointerOverStation()             // new
    //     {
    //         RectTransform rect = (RectTransform)fullSlot.transform;
    //         Canvas canvas = (Canvas)fullSlot.GetComponentInParent(typeof(Canvas));
    //         Camera camera = null;
    //         if (canvas != null)
    //         {
    //             canvas = canvas.rootCanvas;
    //             if (canvas.renderMode != RenderMode.ScreenSpaceOverlay) camera = canvas.worldCamera;
    //         }
    //         return RectTransformUtility.RectangleContainsScreenPoint(rect, Input.mousePosition, camera);
    //     }
    //
    // In the DLL this is done by renaming the original onPointerExit to HideHoverButtons and adding a
    // new onPointerExit. The two initialize methods, which reset the buttons by calling the original
    // method, then call HideHoverButtons() and still hide them immediately.
    //
    // An earlier version of this fix (hide one frame later with Invoke) didn't work. A DLL patched with
    // that version is upgraded: its onPointerExit is replaced and the CancelInvoke in onPointerEnter removed.
    public class RadiofyHoverFix : IFix
    {
        private const string HideMethodName = "HideHoverButtons";
        private const string IsOverMethodName = "IsPointerOverStation";

        public string Name
        {
            get { return "Radiofy station buttons can be clicked"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition stationType = CecilHelpers.FindType(module, "UIRadioPrefab");
            if (HasMethod(stationType, IsOverMethodName))
            {
                return false;
            }

            MethodDefinition hideButtons;
            if (HasMethod(stationType, HideMethodName))
            {
                // Upgrade from the earlier (Invoke) version.
                hideButtons = CecilHelpers.FindMethod(module, "UIRadioPrefab", HideMethodName);
                stationType.Methods.Remove(CecilHelpers.FindMethod(module, "UIRadioPrefab", "onPointerExit"));
                RemoveCancelInvoke(CecilHelpers.FindMethod(module, "UIRadioPrefab", "onPointerEnter"));
            }
            else
            {
                // Rename the original onPointerExit; the initialize methods follow the rename.
                hideButtons = CecilHelpers.FindMethod(module, "UIRadioPrefab", "onPointerExit");
                hideButtons.Name = HideMethodName;
            }

            MethodDefinition isPointerOverStation = CreateIsPointerOverStation(module, stationType);
            stationType.Methods.Add(isPointerOverStation);
            stationType.Methods.Add(CreatePointerExit(module, isPointerOverStation, hideButtons));
            return true;
        }

        // public void onPointerExit() { if (IsPointerOverStation()) return; HideHoverButtons(); }
        private static MethodDefinition CreatePointerExit(ModuleDefinition module, MethodDefinition isPointerOverStation, MethodDefinition hideButtons)
        {
            MethodDefinition method = new MethodDefinition("onPointerExit",
                MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
            ILProcessor il = method.Body.GetILProcessor();
            Instruction ret = il.Create(OpCodes.Ret);

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Call, isPointerOverStation));
            il.Append(il.Create(OpCodes.Brtrue, ret));
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Call, hideButtons));
            il.Append(ret);
            return method;
        }

        // public bool IsPointerOverStation() - see the comment at the top for the C# version.
        private static MethodDefinition CreateIsPointerOverStation(ModuleDefinition module, TypeDefinition stationType)
        {
            FieldDefinition fullSlot = CecilHelpers.FindField(stationType, "fullSlot");

            TypeDefinition gameObjectType = CecilHelpers.FindReferencedType(module, "UnityEngine.GameObject");
            TypeDefinition componentType = CecilHelpers.FindReferencedType(module, "UnityEngine.Component");
            TypeDefinition rectTransformType = CecilHelpers.FindReferencedType(module, "UnityEngine.RectTransform");
            TypeDefinition canvasType = CecilHelpers.FindReferencedType(module, "UnityEngine.Canvas");
            TypeDefinition cameraType = CecilHelpers.FindReferencedType(module, "UnityEngine.Camera");
            TypeDefinition inputType = CecilHelpers.FindReferencedType(module, "UnityEngine.Input");
            TypeDefinition vector2Type = CecilHelpers.FindReferencedType(module, "UnityEngine.Vector2");
            TypeDefinition rectUtilityType = CecilHelpers.FindReferencedType(module, "UnityEngine.RectTransformUtility");
            TypeDefinition systemType = module.TypeSystem.Object.Resolve().Module.GetType("System.Type");

            MethodReference getTransform = module.ImportReference(CecilHelpers.FindMethod(gameObjectType, "get_transform"));
            MethodReference getComponentInParent = module.ImportReference(CecilHelpers.FindMethod(componentType, "GetComponentInParent", "Type"));
            MethodReference getTypeFromHandle = module.ImportReference(CecilHelpers.FindMethod(systemType, "GetTypeFromHandle", "RuntimeTypeHandle"));
            MethodReference getRootCanvas = module.ImportReference(CecilHelpers.FindMethod(canvasType, "get_rootCanvas"));
            MethodReference getRenderMode = module.ImportReference(CecilHelpers.FindMethod(canvasType, "get_renderMode"));
            MethodReference getWorldCamera = module.ImportReference(CecilHelpers.FindMethod(canvasType, "get_worldCamera"));
            MethodReference getMousePosition = module.ImportReference(CecilHelpers.FindMethod(inputType, "get_mousePosition"));
            MethodReference toVector2 = module.ImportReference(CecilHelpers.FindMethod(vector2Type, "op_Implicit", "Vector3"));
            MethodReference containsPoint = module.ImportReference(
                CecilHelpers.FindMethod(rectUtilityType, "RectangleContainsScreenPoint", "RectTransform", "Vector2", "Camera"));

            MethodDefinition method = new MethodDefinition(IsOverMethodName,
                MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
            VariableDefinition canvas = new VariableDefinition(module.ImportReference(canvasType));
            VariableDefinition camera = new VariableDefinition(module.ImportReference(cameraType));
            method.Body.Variables.Add(canvas);
            method.Body.Variables.Add(camera);
            method.Body.InitLocals = true;

            ILProcessor il = method.Body.GetILProcessor();
            Instruction checkPoint = il.Create(OpCodes.Ldarg_0);

            // Canvas canvas = (Canvas)fullSlot.GetComponentInParent(typeof(Canvas));
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fullSlot));
            il.Append(il.Create(OpCodes.Callvirt, getTransform));
            il.Append(il.Create(OpCodes.Ldtoken, module.ImportReference(canvasType)));
            il.Append(il.Create(OpCodes.Call, getTypeFromHandle));
            il.Append(il.Create(OpCodes.Callvirt, getComponentInParent));
            il.Append(il.Create(OpCodes.Castclass, module.ImportReference(canvasType)));
            il.Append(il.Create(OpCodes.Stloc, canvas));

            // Camera camera = null;  (locals start as null)
            // if (canvas != null)
            il.Append(il.Create(OpCodes.Ldloc, canvas));
            il.Append(il.Create(OpCodes.Brfalse, checkPoint));

            // canvas = canvas.rootCanvas;
            il.Append(il.Create(OpCodes.Ldloc, canvas));
            il.Append(il.Create(OpCodes.Callvirt, getRootCanvas));
            il.Append(il.Create(OpCodes.Stloc, canvas));

            // if (canvas.renderMode != ScreenSpaceOverlay) camera = canvas.worldCamera;
            il.Append(il.Create(OpCodes.Ldloc, canvas));
            il.Append(il.Create(OpCodes.Callvirt, getRenderMode));
            il.Append(il.Create(OpCodes.Brfalse, checkPoint));
            il.Append(il.Create(OpCodes.Ldloc, canvas));
            il.Append(il.Create(OpCodes.Callvirt, getWorldCamera));
            il.Append(il.Create(OpCodes.Stloc, camera));

            // return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)fullSlot.transform, Input.mousePosition, camera);
            il.Append(checkPoint);
            il.Append(il.Create(OpCodes.Ldfld, fullSlot));
            il.Append(il.Create(OpCodes.Callvirt, getTransform));
            il.Append(il.Create(OpCodes.Castclass, module.ImportReference(rectTransformType)));
            il.Append(il.Create(OpCodes.Call, getMousePosition));
            il.Append(il.Create(OpCodes.Call, toVector2));
            il.Append(il.Create(OpCodes.Ldloc, camera));
            il.Append(il.Create(OpCodes.Call, containsPoint));
            il.Append(il.Create(OpCodes.Ret));
            return method;
        }

        // Removes "CancelInvoke("HideHoverButtons");" (ldarg.0; ldstr; call CancelInvoke) left by the earlier version.
        private static void RemoveCancelInvoke(MethodDefinition onPointerEnter)
        {
            Mono.Collections.Generic.Collection<Instruction> code = onPointerEnter.Body.Instructions;
            for (int i = 0; i + 2 < code.Count; i++)
            {
                if (code[i].OpCode == OpCodes.Ldarg_0 && code[i + 1].OpCode == OpCodes.Ldstr
                    && CecilHelpers.IsCall(code[i + 2], "CancelInvoke"))
                {
                    code.RemoveAt(i);
                    code.RemoveAt(i);
                    code.RemoveAt(i);
                    return;
                }
            }
        }

        private static bool HasMethod(TypeDefinition type, string methodName)
        {
            foreach (MethodDefinition method in type.Methods)
            {
                if (method.Name == methodName)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
