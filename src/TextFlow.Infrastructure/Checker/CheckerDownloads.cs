namespace TextFlow.Infrastructure.Checker;

/// <summary>The pinned origin of the checker's pack, built by <c>.github/workflows/corrector.yml</c> for the tag <c>corrector-1</c>.</summary>
public static class CheckerDownloads
{
    /// <summary>
    /// Published 2026-12-17 (run 50155838978): LanguageTool 6.8 (es, en, ca, pt) and Eclipse Temurin 21. Unpacked it
    /// takes 216 466 876 bytes in 1105 files; the rules the app writes into it are a few KB. A new pack is a new tag
    /// (corrector-2) and a new folder; the app's own rules never need one (CheckerRules writes them at each start).
    /// </summary>
    public static CheckerSource? Pack { get; } = new(
        new Uri("https://github.com/Kinfo18/TextFlow/releases/download/corrector-1/textflow-corrector-lt-1.zip"),
        159_387_117,
        "0807c4d28a334626aeddab9aafa822fe65a33d5cdd1dbfda28dadb63417b1044",
        UnpackedSize: 230_000_000);
}
