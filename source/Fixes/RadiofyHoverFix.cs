using Mono.Cecil;
using Mono.Cecil.Cil;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: in Radiofy, hovering a station flashes its Play / Remove buttons, and they can't be clicked.
    //
    // The station's FullSlot object shows the buttons on pointer enter and hides them on pointer exit
    // (UIRadioPrefab.onPointerEnter / onPointerExit, hooked up in the prefab). The buttons are children
    // of FullSlot, so this worked in the original Unity 5 build.
    //
    // The game now runs on Unity 2021, whose UI sends the PARENT an exit followed straight away by an
    // enter whenever the mouse moves from one child to another (tile -> Play button). The exit hides
    // the buttons - including the one the mouse just moved onto - and the enter shows them again.
    // That confuses Unity's hover tracking, so it repeats every frame: the buttons flash and can't be clicked.
    //
    // Fix: hide the buttons one frame later, and let an enter cancel a pending hide.
    // Moving between children (exit + enter in the same frame) then never hides them; really leaving
    // the station still does, one frame later.
    //
    //     public void onPointerEnter()
    //     {
    //         CancelInvoke("HideHoverButtons");          // new
    //         playRadioButton.gameObject.SetActive(true);
    //         unsubscribeRadioButton.gameObject.SetActive(true);
    //     }
    //
    //     public void onPointerExit()
    //     {
    //         Invoke("HideHoverButtons", 0f);            // was: hide straight away
    //     }
    //
    //     private void HideHoverButtons()               // new: the original onPointerExit body
    //     {
    //         playRadioButton.gameObject.SetActive(false);
    //         unsubscribeRadioButton.gameObject.SetActive(false);
    //     }
    //
    // In the DLL this is done by renaming the original onPointerExit to HideHoverButtons and adding a
    // new onPointerExit. The two initialize methods, which reset the buttons by calling the original
    // method, then call HideHoverButtons() and still hide them immediately.
    public class RadiofyHoverFix : IFix
    {
        private const string HideMethodName = "HideHoverButtons";

        public string Name
        {
            get { return "Radiofy station buttons can be clicked"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            TypeDefinition stationType = CecilHelpers.FindType(module, "UIRadioPrefab");
            foreach (MethodDefinition existing in stationType.Methods)
            {
                if (existing.Name == HideMethodName)
                {
                    return false;
                }
            }

            MethodDefinition onPointerEnter = CecilHelpers.FindMethod(module, "UIRadioPrefab", "onPointerEnter");
            MethodDefinition onPointerExit = CecilHelpers.FindMethod(module, "UIRadioPrefab", "onPointerExit");
            MethodReference invoke = module.ImportReference(
                CecilHelpers.FindMethodInBaseTypes(stationType.BaseType, "Invoke", 2));
            MethodReference cancelInvoke = module.ImportReference(
                CecilHelpers.FindMethodInBaseTypes(stationType.BaseType, "CancelInvoke", 1));

            // 1. Rename the original onPointerExit() to HideHoverButtons(). Its body - hide the buttons -
            //    stays as it is. The initialize methods call this method directly, so after the rename
            //    they call HideHoverButtons() and still hide the buttons immediately.
            onPointerExit.Name = HideMethodName;

            // 2. Add a new public onPointerExit() that only schedules the hide:
            //    Invoke("HideHoverButtons", 0f);
            //    The prefab calls onPointerExit by name, so it now runs this one.
            MethodDefinition newPointerExit = new MethodDefinition("onPointerExit",
                MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
            ILProcessor exitIL = newPointerExit.Body.GetILProcessor();
            exitIL.Append(exitIL.Create(OpCodes.Ldarg_0));
            exitIL.Append(exitIL.Create(OpCodes.Ldstr, HideMethodName));
            exitIL.Append(exitIL.Create(OpCodes.Ldc_R4, 0f));
            exitIL.Append(exitIL.Create(OpCodes.Call, invoke));
            exitIL.Append(exitIL.Create(OpCodes.Ret));
            stationType.Methods.Add(newPointerExit);

            // 3. onPointerEnter() first cancels a pending hide:  CancelInvoke("HideHoverButtons");
            ILProcessor enterIL = onPointerEnter.Body.GetILProcessor();
            Instruction firstLine = onPointerEnter.Body.Instructions[0];
            CecilHelpers.InsertBefore(enterIL, firstLine,
                enterIL.Create(OpCodes.Ldarg_0),
                enterIL.Create(OpCodes.Ldstr, HideMethodName),
                enterIL.Create(OpCodes.Call, cancelInvoke));

            return true;
        }
    }
}
