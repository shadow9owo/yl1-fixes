using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace YoutubersLifeFixes.Fixes
{
    /// <summary>
    /// Bug: VideoMakerModa compares a color with itself, which is always true:
    ///
    ///     else if (color.Id == color.Id)    // "good total color look" comment
    ///
    /// so the "bad" comment can never appear.
    ///
    /// Fix: compare the outfit's two colors, color.Id == color2.Id,
    /// where color2 = ClothDAO.GetColor(modaSet.Id_color2).
    /// </summary>
    public class TotalColorLookFix : IFix
    {
        public string Name
        {
            get { return "Fashion total color look check"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            bool changed = false;

            foreach (MethodDefinition method in module.GetType("VideoMakerModa").Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                method.Body.SimplifyMacros();

                VariableDefinition color2 = FindColor2Variable(method);
                if (color2 != null && FixSelfComparison(method, color2))
                {
                    changed = true;
                }

                method.Body.OptimizeMacros();
            }

            return changed;
        }

        // Looks for: color2 = ClothDAO.GetColor(modaSet.Id_color2);
        private static VariableDefinition FindColor2Variable(MethodDefinition method)
        {
            Mono.Collections.Generic.Collection<Instruction> code = method.Body.Instructions;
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

        // Looks for: x.Id == x.Id  (two loads of the same Cloth_color variable)
        // and changes the second load to color2.
        private static bool FixSelfComparison(MethodDefinition method, VariableDefinition color2)
        {
            Mono.Collections.Generic.Collection<Instruction> code = method.Body.Instructions;
            bool changed = false;

            for (int i = 0; i + 3 < code.Count; i++)
            {
                bool loadsTwoColorIds =
                    code[i].OpCode == OpCodes.Ldloc
                    && CecilHelpers.IsCall(code[i + 1], "get_Id", "Cloth_color")
                    && code[i + 2].OpCode == OpCodes.Ldloc
                    && CecilHelpers.IsCall(code[i + 3], "get_Id", "Cloth_color");

                if (!loadsTwoColorIds)
                {
                    continue;
                }

                VariableDefinition first = (VariableDefinition)code[i].Operand;
                VariableDefinition second = (VariableDefinition)code[i + 2].Operand;
                if (first == second && first != color2)
                {
                    code[i + 2].Operand = color2;
                    changed = true;
                }
            }

            return changed;
        }
    }
}
