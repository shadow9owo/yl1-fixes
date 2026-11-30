using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace YoutubersLifeFixes.Fixes
{
    /// <summary>
    /// Bug: YoutuberDAO.GetReverseRanking decides which concert venues are open (UIConcert).
    /// Venue 2 needs a value above 10 and venue 3 above 25, but the player always ranks last
    /// because NPC channels grow much faster, so only Neverback Bar is ever available.
    ///
    /// Fix: keep the original ranking, and add a subscriber-based fallback:
    ///
    ///     int rank = (original ranking);
    ///     Channel best = ChannelDAO.getBestChannelYoutuber(y.Id);
    ///     if (best != null)
    ///     {
    ///         if (best.Subscribers >= 1000000 &amp;&amp; rank &lt; 26) rank = 26;
    ///         if (best.Subscribers >= 100000  &amp;&amp; rank &lt; 11) rank = 11;
    ///     }
    ///     return rank;
    /// </summary>
    public class VenueUnlockFix : IFix
    {
        private const long Venue2Subscribers = 100000;
        private const long Venue3Subscribers = 1000000;

        // From the game's balance data: music_concert_unlock_2 = 10, music_concert_unlock_3 = 25.
        // UIConcert opens a venue when GetReverseRanking() is greater than these.
        private const int Venue2Rank = 10 + 1;
        private const int Venue3Rank = 25 + 1;

        public string Name
        {
            get { return "Venue unlock by subscribers"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            MethodDefinition method = CecilHelpers.GetMethod(module, "YoutuberDAO", "GetReverseRanking");
            if (IsAlreadyApplied(method))
            {
                return false;
            }

            MethodDefinition getBestChannel = CecilHelpers.GetMethod(module, "ChannelDAO", "getBestChannelYoutuber");
            MethodDefinition getRanking = CecilHelpers.GetMethod(module, "ChannelDAO", "GetRanking");
            MethodReference getYoutuberId = CecilHelpers.FindCalledMethod(getRanking, "get_Id");
            MethodReference getSubscribers = CecilHelpers.FindCalledMethod(getBestChannel, "get_Subscribers");

            MethodBody body = method.Body;
            body.SimplifyMacros();

            VariableDefinition rank = new VariableDefinition(module.TypeSystem.Int32);
            VariableDefinition channel = new VariableDefinition(getBestChannel.ReturnType);
            VariableDefinition subscribers = new VariableDefinition(module.TypeSystem.Int64);
            body.Variables.Add(rank);
            body.Variables.Add(channel);
            body.Variables.Add(subscribers);
            body.InitLocals = true;

            ILProcessor il = body.GetILProcessor();
            Instruction ret = body.Instructions[body.Instructions.Count - 1];
            Instruction returnRank = il.Create(OpCodes.Ldloc, rank);
            Instruction checkVenue2 = il.Create(OpCodes.Ldloc, subscribers);

            Instruction[] newCode = new Instruction[]
            {
                // rank = (original value); channel = getBestChannelYoutuber(y.Id)
                il.Create(OpCodes.Stloc, rank),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getYoutuberId),
                il.Create(OpCodes.Call, getBestChannel),
                il.Create(OpCodes.Stloc, channel),

                // if (channel == null) return rank
                il.Create(OpCodes.Ldloc, channel),
                il.Create(OpCodes.Brfalse, returnRank),
                il.Create(OpCodes.Ldloc, channel),
                il.Create(OpCodes.Callvirt, getSubscribers),
                il.Create(OpCodes.Stloc, subscribers),

                // venue 3
                il.Create(OpCodes.Ldloc, subscribers),
                il.Create(OpCodes.Ldc_I8, Venue3Subscribers),
                il.Create(OpCodes.Blt, checkVenue2),
                il.Create(OpCodes.Ldloc, rank),
                il.Create(OpCodes.Ldc_I4, Venue3Rank),
                il.Create(OpCodes.Bge, checkVenue2),
                il.Create(OpCodes.Ldc_I4, Venue3Rank),
                il.Create(OpCodes.Stloc, rank),

                // venue 2
                checkVenue2,
                il.Create(OpCodes.Ldc_I8, Venue2Subscribers),
                il.Create(OpCodes.Blt, returnRank),
                il.Create(OpCodes.Ldloc, rank),
                il.Create(OpCodes.Ldc_I4, Venue2Rank),
                il.Create(OpCodes.Bge, returnRank),
                il.Create(OpCodes.Ldc_I4, Venue2Rank),
                il.Create(OpCodes.Stloc, rank),

                returnRank,
            };

            foreach (Instruction instruction in newCode)
            {
                il.InsertBefore(ret, instruction);
            }

            body.OptimizeMacros();
            return true;
        }

        private static bool IsAlreadyApplied(MethodDefinition method)
        {
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (instruction.OpCode == OpCodes.Ldc_I8 && (long)instruction.Operand == Venue3Subscribers)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
