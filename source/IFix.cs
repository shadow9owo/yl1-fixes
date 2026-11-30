using Mono.Cecil;

namespace YoutubersLifeFixes
{
    public interface IFix
    {
        string Name { get; }

        bool Apply(ModuleDefinition module);
    }
}
