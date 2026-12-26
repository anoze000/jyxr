using System.Text.Json;

namespace Game.Core.Persistence;

// Only typed scalar data crosses save boundaries. Never retain an object, task or owner.
public sealed record ModValueRecord(string Key, string Scope, int Version, string Type, JsonElement Value);
