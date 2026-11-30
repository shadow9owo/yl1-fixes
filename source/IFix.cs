using Mono.Cecil;

namespace YoutubersLifeFixes
{
    /// <summary>One bug fix that can be applied to the game's Assembly-CSharp module.</summary>
    public interface IFix
    {
        string Name { get; }

        /// <summary>Applies the fix. Returns false if it was already applied.</summary>
        bool Apply(ModuleDefinition module);
    }
}
