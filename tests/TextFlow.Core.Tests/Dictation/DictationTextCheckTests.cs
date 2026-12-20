using TextFlow.Contracts.Voice;
using TextFlow.Core.Dictation;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>V0.2 H4.1: which transcriptions are typed and which are only offered.</summary>
public sealed class DictationTextCheckTests
{
    private static readonly TranscriptionQuality Clear = new(Confidence: 0.86, SpeechMs: 2000);

    [Theory]
    [InlineData("El rider indica que el local está cerrado y el pedido no está confirmado.")]
    [InlineData("Necesito que actualices el ticket en Jira y lo marques como resuelto.")]
    [InlineData("Gracias.")]
    [InlineData("Muchas gracias por ver el pedido con nosotros.")]
    [InlineData("No, no, no, no, eso no es.")]
    [InlineData("Revisa el dashboard de stock en Slack después del standup.")]
    [InlineData("Cancela el pickup and go del cliente.")]
    [InlineData("El pingüino de Núñez pidió açaí.")]
    [InlineData("OK")]
    [InlineData("ana arroba correo punto com, luis arroba correo.com")]
    [InlineData("Pulsa Sign in to the portal")]
    [InlineData("El cliente conduce un Škoda")]
    [InlineData("12, 12, 12")]
    public void OrdinarySpanish_IsTrusted(string text)
    {
        Assert.Equal(DictationDoubt.None, DictationTextCheck.Evaluate(text, Clear));
    }

    [Theory]
    [InlineData("Sous-titrage Société Radio-Canada")]
    [InlineData("Sous-titrage: N.")]
    [InlineData("Subtítulos realizados por la comunidad de Amara.org")]
    [InlineData("¡Gracias por ver el video!")]
    public void PhrasesWhisperInvents_AreDoubted(string text)
    {
        Assert.Equal(DictationDoubt.KnownInvention, DictationTextCheck.Evaluate(text, Clear));
    }

    [Theory]
    [InlineData("Hvað er að það?")]
    [InlineData("Спасибо за просмотр")]
    [InlineData("ご視聴ありがとうございました")]
    [InlineData("The customer is waiting for the order and you have to call them.")]
    [InlineData("Je vous remercie pour votre patience avec nous.")]
    [InlineData("Eu não sei o que você quer fazer com isso.")]
    public void OtherLanguages_AreDoubted(string text)
    {
        Assert.Equal(DictationDoubt.OtherLanguage, DictationTextCheck.Evaluate(text, Clear));
    }

    [Theory]
    [InlineData("Uno, dos, tres, uno, dos, tres, uno, dos, tres.")]
    [InlineData("cero cero cero cero cero cero siete")]
    public void RepeatedNumbers_SpelledOut_AreNotALoop(string text)
    {
        Assert.Equal(DictationDoubt.None, DictationTextCheck.Evaluate(text, Clear));
    }

    [Theory]
    [InlineData("el pedido del cliente el pedido del cliente el pedido del cliente")]
    [InlineData("Vale. Sí, sí, sí, sí, sí, sí, sí.")]
    public void Loops_AreDoubted(string text)
    {
        Assert.Equal(DictationDoubt.Repetition, DictationTextCheck.Evaluate(text, Clear));
    }

    [Theory]
    [InlineData(0.64, DictationDoubt.LowConfidence)]
    [InlineData(0.65, DictationDoubt.None)]
    public void LowConfidence_IsDoubted(double confidence, DictationDoubt expected)
    {
        Assert.Equal(expected, DictationTextCheck.Evaluate("Solicito al rider", Clear with { Confidence = confidence }));
    }

    [Fact]
    public void EngineWithoutConfidence_IsNotDoubted()
    {
        var parakeet = Clear with { Confidence = null };

        Assert.Equal(DictationDoubt.None, DictationTextCheck.Evaluate("Solicito al rider", parakeet));
        Assert.Equal(DictationDoubt.KnownInvention, DictationTextCheck.Evaluate("Gracias por ver el video", parakeet));
    }

    [Fact]
    public void WithoutQuality_OnlyTheTextIsJudged()
    {
        Assert.Equal(DictationDoubt.None, DictationTextCheck.Evaluate("Solicito al rider", null));
        Assert.Equal(DictationDoubt.KnownInvention, DictationTextCheck.Evaluate("Gracias por ver el video", null));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("¿Qué tal, rider?", 3)]
    public void CountsWords(string text, int expected) => Assert.Equal(expected, DictationTextCheck.CountWords(text));
}
