using System.Text.Json.Serialization;
using UnityJanitor.Core.DuplicateLinking;
using UnityJanitor.Core.MetaScanning;

namespace UnityJanitor.Cli.Output;

/// <summary>
/// --json 契约的序列化器（source generator，AOT 安全）。
/// camelCase、枚举输出字符串；契约只做 additive 扩展——加字段可以，不改名、不改语义。
/// guid 与 diff、dup scan 直接序列化引擎返回类型（IReadOnlyList&lt;DuplicateGuidGroup&gt; /
/// ProjectDiffResult / DuplicateScanResult），不另设包络。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(JsonError))]
[JsonSerializable(typeof(FilePointer))]
[JsonSerializable(typeof(LibScanReport))]
[JsonSerializable(typeof(LibCleanReport))]
[JsonSerializable(typeof(BuildScanReport))]
[JsonSerializable(typeof(FindReport))]
[JsonSerializable(typeof(IReadOnlyList<DuplicateGuidGroup>))]
[JsonSerializable(typeof(ProjectDiffResult))]
[JsonSerializable(typeof(DuplicateScanResult))]
[JsonSerializable(typeof(DupLinkReport))]
[JsonSerializable(typeof(ArchiveReport))]
[JsonSerializable(typeof(PatchReport))]
public sealed partial class JsonContext : JsonSerializerContext;
