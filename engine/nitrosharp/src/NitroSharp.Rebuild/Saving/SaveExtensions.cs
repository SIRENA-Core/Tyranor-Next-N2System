using System.IO;

namespace NitroSharp.Saving;

internal enum SaveScope
{
    /// <summary>Belongs to one save slot.</summary>
    Slot,
    /// <summary>Shared by all slots, like the '#' flags.</summary>
    Global
}

/// <summary>State outside the entity tree (backlog, mixer settings...). Register with SaveManager.Register.</summary>
internal interface ISaveParticipant
{
    string SaveKey { get; }
    SaveScope SaveScope { get; }
    void Save(BinaryWriter writer);
    /// <summary>Restores the state; null means the save has none and the state must be reset.</summary>
    void Load(BinaryReader? reader);
}

/// <summary>
/// An entity type the snapshot does not know about (sound, video...). Its factory is registered with
/// SaveManager.RegisterEntity under <see cref="SaveKind"/>. Name, children, aliases and the common
/// entity flags are restored by the engine.
/// </summary>
internal interface ISaveableEntity
{
    string SaveKind { get; }
    void Save(BinaryWriter writer);
}

internal delegate Entity SavedEntityFactory(EntityName name, Entity parent, BinaryReader reader);
