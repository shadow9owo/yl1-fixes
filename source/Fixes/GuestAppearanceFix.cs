using System;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Mono.Collections.Generic;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: the "Guest Star" talent (internally Capitulos) is described as
    // "Get some of your friend's subscribers by making guest appearances in their videos",
    // but the reward is 10% of (their subscribers - your subscribers). When you are bigger
    // than the host, that is negative and you LOSE up to 10,000 subscribers:
    //
    //     num = (int)((channel.Subscribers - channel2.Subscribers) * 0.1f);
    //     num = (int)(num * Random.Range(0.6f, 1.4f));
    //     num = Mathf.Max(-10000, num);        // only limits the loss
    //
    // The same code is in the gaming (StoryMakeVideoOutside) and cooking
    // (StoryMakeVideoCocinaOutside) guest appearances.
    //
    // Fix: never take subscribers away, matching the talent description:
    //
    //     num = Mathf.Max(0, num);
    public class GuestAppearanceFix : IFix
    {
        private const int OriginalMinimum = -10000;
        private const int FixedMinimum = 0;

        private static readonly string[] GuestAppearanceStories = new string[]
        {
            "StoryMakeVideoOutside",
            "StoryMakeVideoCocinaOutside",
        };

        public string Name
        {
            get { return "Guest appearances never lose subscribers"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            bool changed = false;

            foreach (string storyType in GuestAppearanceStories)
            {
                MethodDefinition method = CecilHelpers.FindMethod(module, storyType, "CheckCompleteStory");
                method.Body.SimplifyMacros();

                Instruction minimum = FindSubscriberMinimum(method);
                int value = (int)minimum.Operand;

                if (value == OriginalMinimum)
                {
                    minimum.Operand = FixedMinimum;
                    changed = true;
                }
                else if (value != FixedMinimum)
                {
                    throw new Exception(storyType + ": unexpected subscriber minimum " + value);
                }

                method.Body.OptimizeMacros();
            }

            return changed;
        }

        // Finds the constant in "Mathf.Max(<minimum>, num)":
        //     ldc.i4 <minimum>;  ldloc num;  call Mathf.Max(int, int)
        private static Instruction FindSubscriberMinimum(MethodDefinition method)
        {
            Collection<Instruction> code = method.Body.Instructions;
            for (int i = 0; i + 2 < code.Count; i++)
            {
                if (code[i].OpCode == OpCodes.Ldc_I4
                    && code[i + 1].OpCode == OpCodes.Ldloc
                    && CecilHelpers.IsCall(code[i + 2], "Max", "Mathf"))
                {
                    return code[i];
                }
            }
            throw new Exception(method.DeclaringType.Name + ".CheckCompleteStory: subscriber minimum not found");
        }
    }
}
