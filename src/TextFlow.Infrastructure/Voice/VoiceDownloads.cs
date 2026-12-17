namespace TextFlow.Infrastructure.Voice;

/// <summary>The pinned origins of the voice files (ADR-0009 §H0.5): fixed revision, size and SHA-256, never "latest".</summary>
public static class VoiceDownloads
{
    /// <summary>whisper.cpp large-v3-turbo q5_0 from Hugging Face, revision 5359861 (MIT, OpenAI Whisper weights).</summary>
    public static readonly Uri ModelSource = new(
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-large-v3-turbo-q5_0.bin");

    public const long ModelSize = 574_041_195;

    public const string ModelSha256 = "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2";

    /// <summary>The pack built by <c>.github/workflows/voz-gpu.yml</c> for the tag <c>voz-gpu-1</c>.</summary>
    public static readonly Uri GpuPackSource = new(
        "https://github.com/Kinfo18/TextFlow/releases/download/voz-gpu-1/textflow-voz-cuda12-1.zip");

    public const long GpuPackSize = 644_691_012;

    public const string GpuPackSha256 = "39bdab6453f63eda55ad7315200524815d32757e05d437253198e73db9130687";

    /// <summary>What the pack takes once unpacked (the DLL are ~1.1 GB, the zip ~620 MB).</summary>
    public const long GpuPackUnpackedSize = 1_150_000_000;

    /// <summary>
    /// The CPU fallback (V0.2 H4.2): Parakeet TDT 0.6b v3 int8 (NVIDIA, CC-BY-4.0), sherpa-onnx export by csukuangfj at
    /// revision 47ae16f (2026-12-14): the repo was re-uploaded several times with a different encoder, so it is pinned.
    /// </summary>
    public static IReadOnlyList<PinnedFile> CpuModel { get; } =
    [
        Parakeet("encoder.int8.onnx", 653_312_901, "269c3819b33395c9a85b68afa6378d76cb52ccb2f38cb9e657285c23e0a1ebe8"),
        Parakeet("decoder.int8.onnx", 11_845_274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
        Parakeet("joiner.int8.onnx", 6_355_277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
        Parakeet("tokens.txt", 93_939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
        Parakeet("bpe.vocab", 117_408, "41d5e71b3591642eff088151efd7acd4e750124cc0054c8ba9fa3245187a4804"),
    ];

    private static PinnedFile Parakeet(string name, long size, string sha256) => new(
        name,
        new Uri($"https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/47ae16ffe8296c615b38407145d645adf5f9e8c0/{name}"),
        size,
        sha256);
}

/// <summary>One file of a model folder, at a fixed origin.</summary>
public sealed record PinnedFile(string Name, Uri Source, long Size, string Sha256);
