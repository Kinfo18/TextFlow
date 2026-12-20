using TextFlow.Core.Dictation;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>Dictated numbers and times come out in digits with both engines.</summary>
public sealed class SpokenNumbersTests
{
    [Theory]
    [InlineData("esperar diez minutos", "esperar 10 minutos")]
    [InlineData("Dos pedidos", "2 pedidos")]
    [InlineData("de cinco a siete días", "de 5 a 7 días")]
    [InlineData("treinta y cinco", "35")]
    [InlineData("treinta y una órdenes", "31 órdenes")]
    [InlineData("veintidós, veintitres y veintiún", "22, 23 y 21")]
    [InlineData("cien", "100")]
    [InlineData("ciento cinco", "105")]
    [InlineData("trescientas cuarenta y dos", "342")]
    [InlineData("mil quinientos", "1500")]
    [InlineData("dos mil veintiséis", "2026")]
    [InlineData("ciento veinte mil pesos", "120000 pesos")]
    [InlineData("treinta y un mil", "31000")]
    [InlineData("dos mil tres mil", "2000 3000")]
    [InlineData("dos millones", "2 millones")]
    [InlineData("un millón quinientos mil", "1500000")]
    [InlineData("cero", "0")]
    [InlineData("tres cero cinco", "3 0 5")]
    [InlineData("veinte, treinta", "20, 30")]
    [InlineData("dos horas y quince minutos", "2 horas y 15 minutos")]
    [InlineData("Son tres. Cuatro no.", "Son 3. 4 no.")]
    public void Numbers_AreWrittenWithDigits(string heard, string expected) => Assert.Equal(expected, SpokenNumbers.Write(heard));

    [Theory]
    [InlineData("Uno.", "1.")]
    [InlineData("uno dos tres", "1 2 3")]
    [InlineData("Uno, dos, tres", "1, 2, 3")]
    [InlineData("tres, dos, uno", "3, 2, 1")]
    [InlineData("uno o dos", "1 o 2")]
    [InlineData("la opción uno", "la opción 1")]
    [InlineData("uno por ciento", "1 por ciento")]
    public void Uno_IsANumber_WhenItCounts(string heard, string expected) => Assert.Equal(expected, SpokenNumbers.Write(heard));

    [Theory]
    [InlineData("a las cuatro y media", "a las 4:30")]
    [InlineData("a las tres y cuarto", "a las 3:15")]
    [InlineData("Las cinco menos cuarto", "Las 4:45")]
    [InlineData("a la una menos diez", "a la 12:50")]
    [InlineData("a la una y media", "a la 1:30")]
    [InlineData("a las tres y cinco", "a las 3:05")]
    [InlineData("a las tres y ocho minutos", "a las 3:08")]
    [InlineData("a las tres cero cinco", "a las 3:05")]
    [InlineData("a las tres quince", "a las 3:15")]
    [InlineData("a las diez cuarenta y cinco de la noche", "a las 10:45 de la noche")]
    [InlineData("a las catorce treinta", "a las 14:30")]
    [InlineData("tres y treinta de la tarde", "3:30 de la tarde")]
    [InlineData("tres quince p.m.", "3:15 p.m.")]
    [InlineData("a las nueve", "a las 9")]
    [InlineData("a la una", "a la 1")]
    [InlineData("la una de la tarde", "la 1 de la tarde")]
    [InlineData("entre las cinco y media y las seis", "entre las 5:30 y las 6")]
    public void Times_AreWrittenAsOnAClock(string heard, string expected) => Assert.Equal(expected, SpokenNumbers.Write(heard));

    [Theory]
    [InlineData("a las 3 y media", "a las 3:30")]
    [InlineData("a las 3 y 15", "a las 3:15")]
    [InlineData("a las 5 menos cuarto", "a las 4:45")]
    public void Times_HalfInDigits_AsWhisperWritesThem_AreCompleted(string heard, string expected) =>
        Assert.Equal(expected, SpokenNumbers.Write(heard));

    [Theory]
    [InlineData("entre las cinco y diez", "entre las 5 y 10")]
    [InlineData("las dos órdenes", "las 2 órdenes")]
    [InlineData("las cinco, quince minutos tarde", "las 5, 15 minutos tarde")]
    [InlineData("dos horas y media", "2 horas y media")]
    [InlineData("las treinta y cinco órdenes", "las 35 órdenes")]
    public void NotATime_IsOnlyANumber(string heard, string expected) => Assert.Equal(expected, SpokenNumbers.Write(heard));

    [Theory]
    [InlineData("Dame un momento, es una bebida o un postre")]
    [InlineData("Uno nunca sabe")]
    [InlineData("cada uno")]
    [InlineData("uno de los pedidos")]
    [InlineData("uno por uno")]
    [InlineData("Mil gracias")]
    [InlineData("un millón de gracias")]
    [InlineData("por ciento")]
    [InlineData("ni la una ni la otra")]
    [InlineData("a la una y a la otra")]
    [InlineData("5 mil doscientos")]
    [InlineData("media hora y un cuarto")]
    [InlineData("Escribe a dos@empresa.com, ana.tres@x.co o mira www.dos.com/tres")]
    [InlineData("Son 3.5, 1,5 y las 10:30")]
    [InlineData("a las 9:15 y 20/12/2026")]
    [InlineData("")]
    public void WhatIsNotClearlyANumber_StaysAsHeard(string heard) => Assert.Equal(heard, SpokenNumbers.Write(heard));
}
