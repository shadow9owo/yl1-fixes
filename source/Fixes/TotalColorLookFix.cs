using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Mono.Collections.Generic;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: the fashion "total color look" check compares a color with itself:
    //
    //     else if (color.Id == color.Id)    // always true
    //
    // so every outfit gets the "good" comment and the "bad" one can never appear.
    //
    // Fix: compare the outfit's two colors, color.Id == color2.Id,
    // where color2 = ClothDAO.GetColor(modaSet.Id_color2).
    public class TotalColorLookFix : IFix
    {
        public string Name
        {
            get { return "Fashion total color look check"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            bool changed = false;

            foreach (MethodDefinition method in CecilHelpers.FindType(module, "VideoMakerModa").Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                method.Body.SimplifyMacros();

                VariableDefinition color2 = FindColor2(method);
                if (color2 != null && ReplaceSelfComparison(method, color2))
                {
                    changed = true;
                }

                method.Body.OptimizeMacros();
            }

            return changed;
        }

        // Finds the variable in: color2 = ClothDAO.GetColor(modaSet.Id_color2);
        private static VariableDefinition FindColor2(MethodDefinition method)
        {
            Collection<Instruction> code = method.Body.Instructions;
            for (int i = 0; i + 2 < code.Count; i++)
            {
                if (CecilHelpers.IsCall(code[i], "get_Id_color2")
                    && CecilHelpers.IsCall(code[i + 1], "GetColor")
                    && code[i + 2].OpCode == OpCodes.Stloc)
                {
                    return (VariableDefinition)code[i + 2].Operand;
                }
            }
            return null;
        }

        // Turns "x.Id == x.Id" (same Cloth_color variable twice) into "x.Id == color2.Id".
        private static bool ReplaceSelfComparison(MethodDefinition method, VariableDefinition color2)
        {
            Collection<Instruction> code = method.Body.Instructions;
            bool changed = false;

            for (int i = 0; i + 3 < code.Count; i++)
            {
                // ldloc x;  call Cloth_color.get_Id;  ldloc y;  call Cloth_color.get_Id
                bool comparesTwoColorIds =
                    code[i].OpCode == OpCodes.Ldloc && CecilHelpers.IsCall(code[i + 1], "get_Id", "Cloth_color")
                    && code[i + 2].OpCode == OpCodes.Ldloc && CecilHelpers.IsCall(code[i + 3], "get_Id", "Cloth_color");
                if (!comparesTwoColorIds)
                {
                    continue;
                }

                VariableDefinition left = (VariableDefinition)code[i].Operand;
                VariableDefinition right = (VariableDefinition)code[i + 2].Operand;
                if (left == right && left != color2)
                {
                    code[i + 2].Operand = color2;
                    changed = true;
                }
            }

            return changed;
        }
    }
}
