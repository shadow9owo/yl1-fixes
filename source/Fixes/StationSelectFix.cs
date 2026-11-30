using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace YoutubersLifeFixes.Fixes
{
    /// <summary>
    /// Bug: in the video creation screen you can't switch back to Station 1.
    ///
    /// UIVideoCreativity.setPCGroup rebuilds the station dropdown with ClearAndAddOptions,
    /// which calls Unity's Dropdown.ClearOptions() and silently resets the value to 0 (Station 1).
    /// It then writes the selected station's name into the caption by hand, but never restores
    /// the dropdown's value. The dropdown therefore "thinks" Station 1 is selected while showing
    /// another station, and clicking Station 1 does nothing because the value doesn't change.
    ///
    /// Fix: right after rebuilding the options, restore the value without firing the callback
    /// (the resolution dropdown a few lines further down already restores its value):
    ///
    ///     dropPCGroups.ClearAndAddOptions(...);
    ///     dropPCGroups.SetValueWithoutNotify(UIController.instance.pc_group_selected);
    /// </summary>
    public class StationSelectFix : IFix
    {
        public string Name
        {
            get { return "Station 1 can be selected again"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            MethodDefinition method = CecilHelpers.GetMethod(module, "UIVideoCreativity", "setPCGroup");
            Mono.Collections.Generic.Collection<Instruction> code = method.Body.Instructions;

            foreach (Instruction instruction in code)
            {
                if (CecilHelpers.IsCall(instruction, "SetValueWithoutNotify"))
                {
                    return false;
                }
            }

            FieldReference dropPCGroups = null;
            FieldReference pcGroupSelected = null;
            MethodReference getUIController = null;
            Instruction rebuild = null;

            for (int i = 0; i < code.Count; i++)
            {
                FieldReference field = code[i].Operand as FieldReference;
                if (field != null && field.Name == "dropPCGroups")
                {
                    dropPCGroups = field;
                }
                if (field != null && field.Name == "pc_group_selected" && pcGroupSelected == null)
                {
                    pcGroupSelected = field;
                }
                if (getUIController == null && CecilHelpers.IsCall(code[i], "get_instance", "UIController"))
                {
                    getUIController = (MethodReference)code[i].Operand;
                }
                // the ClearAndAddOptions call that rebuilds dropPCGroups
                if (rebuild == null && CecilHelpers.IsCall(code[i], "ClearAndAddOptions") && dropPCGroups != null
                    && LoadsField(code, i, "dropPCGroups"))
                {
                    rebuild = code[i];
                }
            }

            if (dropPCGroups == null || pcGroupSelected == null || getUIController == null || rebuild == null)
            {
                throw new Exception("UIVideoCreativity.setPCGroup: station dropdown rebuild not found");
            }

            MethodReference setValueWithoutNotify = module.ImportReference(FindDropdownMethod(dropPCGroups, "SetValueWithoutNotify"));

            ILProcessor il = method.Body.GetILProcessor();
            Instruction[] newCode = new Instruction[]
            {
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldfld, dropPCGroups),
                il.Create(OpCodes.Call, getUIController),
                il.Create(OpCodes.Ldfld, pcGroupSelected),
                il.Create(OpCodes.Callvirt, setValueWithoutNotify),
            };

            Instruction insertAfter = rebuild;
            foreach (Instruction instruction in newCode)
            {
                il.InsertAfter(insertAfter, instruction);
                insertAfter = instruction;
            }

            method.Body.OptimizeMacros();
            return true;
        }

        // True if the call at callIndex is made on the given field, e.g. this.dropPCGroups.ClearAndAddOptions(...)
        // (the field load is a few instructions before the call, before its arguments are pushed).
        private static bool LoadsField(Mono.Collections.Generic.Collection<Instruction> code, int callIndex, string fieldName)
        {
            for (int i = callIndex - 1; i >= 0 && i >= callIndex - 6; i--)
            {
                FieldReference field = code[i].Operand as FieldReference;
                if (field != null && code[i].OpCode == OpCodes.Ldfld)
                {
                    return field.Name == fieldName;
                }
            }
            return false;
        }

        // Walks up from DropDownImproved to UnityEngine.UI.Dropdown to find the method.
        private static MethodDefinition FindDropdownMethod(FieldReference dropdownField, string methodName)
        {
            TypeDefinition type = dropdownField.FieldType.Resolve();
            while (type != null)
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (method.Name == methodName && method.Parameters.Count == 1)
                    {
                        return method;
                    }
                }
                type = type.BaseType == null ? null : type.BaseType.Resolve();
            }
            throw new Exception("Dropdown." + methodName + " not found");
        }
    }
}
