using System.Text.Json.Serialization;

namespace CouchDebrief.Core;

/// <summary>Compile-time JSON for the files the core saves, so the app runs under Native AOT (no reflection).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, Converters = [typeof(ToneConverter), typeof(VariantConverter)])]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(List<PlaySession>))]
partial class CoreJson : JsonSerializerContext;
