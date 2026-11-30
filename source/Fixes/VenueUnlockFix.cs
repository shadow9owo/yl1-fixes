using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace YoutubersLifeFixes.Fixes
{
    // Bug: concert venues 2 and 3 never unlock.
    //
    // UIConcert opens venue 2 when YoutuberDAO.GetReverseRanking() is above 10 and venue 3
    // when it is above 25. That means outranking 10 / 25 of the ~80 NPC channels, but NPC
    // channels grow much faster than the player, so the player stays last and only
    // Neverback Bar is ever available.
    //
    // Fix: keep the original ranking and add a subscriber-based fallback. After the change,
    // GetReverseRanking reads:
    //
    //     int rank = ChannelDAO.GetChannelsCount() - ChannelDAO.GetRanking(y) + 1;   // original
    //     Channel channel = ChannelDAO.getBestChannelYoutuber(y.Id);
    //     if (channel != null)
    //     {
    //         long subscribers = channel.Subscribers;
    //         if (subscribers >= 1000000 && rank < 26) rank = 26;   // venue 3
    //         if (subscribers >= 100000  && rank < 11) rank = 11;   // venue 2
    //     }
    //     return rank;
    public class VenueUnlockFix : IFix
    {
        private const long Venue2Subscribers = 100000;
        private const long Venue3Subscribers = 1000000;

        // From the game's balance data: music_concert_unlock_2 = 10, music_concert_unlock_3 = 25.
        // A venue opens when the reverse ranking is greater than these.
        private const int Venue2Rank = 10 + 1;
        private const int Venue3Rank = 25 + 1;

        public string Name
        {
            get { return "Venue unlock by subscribers"; }
        }

        public bool Apply(ModuleDefinition module)
        {
            MethodDefinition method = CecilHelpers.FindMethod(module, "YoutuberDAO", "GetReverseRanking");
            if (IsAlreadyApplied(method))
            {
                return false;
            }

            MethodDefinition getBestChannel = CecilHelpers.FindMethod(module, "ChannelDAO", "getBestChannelYoutuber");
            MethodDefinition getRanking = CecilHelpers.FindMethod(module, "ChannelDAO", "GetRanking");
            MethodReference getYoutuberId = CecilHelpers.FindCalledMethod(getRanking, "get_Id");
            MethodReference getSubscribers = CecilHelpers.FindCalledMethod(getBestChannel, "get_Subscribers");

            MethodBody body = method.Body;
            body.SimplifyMacros();

            VariableDefinition rank = AddLocal(body, module.TypeSystem.Int32);
            VariableDefinition channel = AddLocal(body, getBestChannel.ReturnType);
            VariableDefinition subscribers = AddLocal(body, module.TypeSystem.Int64);

            // The original method ends with "<compute rank>; ret". New code goes before the ret,
            // so the originally computed value is on the stack when it starts.
            ILProcessor il = body.GetILProcessor();
            Instruction ret = body.Instructions[body.Instructions.Count - 1];
            Instruction returnRank = il.Create(OpCodes.Ldloc, rank);

            CecilHelpers.InsertBefore(il, ret,
                // int rank = <original value>;
                il.Create(OpCodes.Stloc, rank),

                // Channel channel = ChannelDAO.getBestChannelYoutuber(y.Id);
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getYoutuberId),
                il.Create(OpCodes.Call, getBestChannel),
                il.Create(OpCodes.Stloc, channel),

                // if (channel == null) return rank;
                il.Create(OpCodes.Ldloc, channel),
                il.Create(OpCodes.Brfalse, returnRank),

                // long subscribers = channel.Subscribers;
                il.Create(OpCodes.Ldloc, channel),
                il.Create(OpCodes.Callvirt, getSubscribers),
                il.Create(OpCodes.Stloc, subscribers));

            InsertRaiseRank(il, ret, subscribers, rank, Venue3Subscribers, Venue3Rank);
            InsertRaiseRank(il, ret, subscribers, rank, Venue2Subscribers, Venue2Rank);

            // return rank;
            CecilHelpers.InsertBefore(il, ret, returnRank);

            body.InitLocals = true;
            body.OptimizeMacros();
            return true;
        }

        // Inserts: if (subscribers >= minSubscribers && rank < newRank) rank = newRank;
        private static void InsertRaiseRank(ILProcessor il, Instruction before,
            VariableDefinition subscribers, VariableDefinition rank, long minSubscribers, int newRank)
        {
            Instruction skip = il.Create(OpCodes.Nop);

            CecilHelpers.InsertBefore(il, before,
                // if (subscribers < minSubscribers) skip;
                il.Create(OpCodes.Ldloc, subscribers),
                il.Create(OpCodes.Ldc_I8, minSubscribers),
                il.Create(OpCodes.Blt, skip),

                // if (rank >= newRank) skip;
                il.Create(OpCodes.Ldloc, rank),
                il.Create(OpCodes.Ldc_I4, newRank),
                il.Create(OpCodes.Bge, skip),

                // rank = newRank;
                il.Create(OpCodes.Ldc_I4, newRank),
                il.Create(OpCodes.Stloc, rank),

                skip);
        }

        private static VariableDefinition AddLocal(MethodBody body, TypeReference type)
        {
            VariableDefinition variable = new VariableDefinition(type);
            body.Variables.Add(variable);
            return variable;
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
