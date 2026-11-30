using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Collections.Generic;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: in the video recording screen you can't switch back to Station 1.
    //
    // UIVideoCreativity.setPCGroup rebuilds the station dropdown with ClearAndAddOptions,
    // which calls Unity's Dropdown.ClearOptions() and silently resets the value to 0 (Station 1).
    // It then writes the selected station's name into the caption by hand, but never restores
    // the value. So the dropdown shows e.g. "Station 2" while internally Station 1 is selected,
    // and clicking Station 1 does nothing because the value doesn't change.
    //
    // Fix: restore the value right after rebuilding the options, without firing the change
    // callback again (the resolution dropdown a few lines further down already does this):
    //
    //     dropPCGroups.ClearAndAddOptions(...);
    //     dropPCGroups.SetValueWithoutNotify(UIController.instance.pc_group_selected);
    public class StationSelectFix : IFix
    {
        public string Name
        {
            get { return "Station 1 can be selected again"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            MethodDefinition method = CecilHelpers.FindMethod(module, "UIVideoCreativity", "setPCGroup");
            if (CecilHelpers.ContainsCall(method, "SetValueWithoutNotify"))
            {
                return false;
            }

            FieldDefinition dropPCGroups = CecilHelpers.FindField(CecilHelpers.FindType(module, "UIVideoCreativity"), "dropPCGroups");
            MethodDefinition getUIController = CecilHelpers.FindMethod(module, "UIController", "get_instance");
            FieldDefinition pcGroupSelected = CecilHelpers.FindField(CecilHelpers.FindType(module, "UIController"), "pc_group_selected");
            MethodReference setValueWithoutNotify = module.ImportReference(
                CecilHelpers.FindMethodInBaseTypes(dropPCGroups.FieldType, "SetValueWithoutNotify", 1));

            Instruction rebuild = FindStationListRebuild(method);

            ILProcessor il = method.Body.GetILProcessor();
            CecilHelpers.InsertAfter(il, rebuild,
                // this.dropPCGroups.SetValueWithoutNotify(UIController.instance.pc_group_selected);
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, dropPCGroups),
                il.Create(OpCodes.Call, getUIController),
                il.Create(OpCodes.Ldfld, pcGroupSelected),
                il.Create(OpCodes.Callvirt, setValueWithoutNotify));

            return true;
        }

        // Finds "this.dropPCGroups.ClearAndAddOptions(...)". The method rebuilds several dropdowns,
        // so for each ClearAndAddOptions call, look back at which field the call is made on:
        //     ldarg.0;  ldfld dropPCGroups;  (arguments...);  callvirt ClearAndAddOptions
        private static Instruction FindStationListRebuild(MethodDefinition method)
        {
            Collection<Instruction> code = method.Body.Instructions;
            for (int i = 0; i < code.Count; i++)
            {
                if (!CecilHelpers.IsCall(code[i], "ClearAndAddOptions"))
                {
                    continue;
                }

                for (int back = i - 1; back >= 0 && back >= i - 6; back--)
                {
                    if (code[back].OpCode == OpCodes.Ldfld)
                    {
                        if (CecilHelpers.IsFieldLoad(code[back], "dropPCGroups"))
                        {
                            return code[i];
                        }
                        break;
                    }
                }
            }
            throw new Exception("UIVideoCreativity.setPCGroup: station dropdown rebuild not found");
        }
    }
}
