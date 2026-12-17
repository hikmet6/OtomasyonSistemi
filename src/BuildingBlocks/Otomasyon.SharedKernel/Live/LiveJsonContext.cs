using System.Text.Json;
using System.Text.Json.Serialization;

namespace Otomasyon.SharedKernel.Live;

/// <summary>
/// The live signal's JSON, generated at build time (issue 17, K2): the trimmed WebAssembly client cannot rely on
/// reflection. camelCase, enums as numbers, unknown fields ignored (the web defaults).
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(LiveSignal))]
public sealed partial class LiveJsonContext : JsonSerializerContext;
