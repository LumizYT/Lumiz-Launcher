namespace LumizLauncher.Core.Interfaces;

public interface ILumizModule
{
    string Id { get; }

    string Name { get; }

    string Description { get; }
}