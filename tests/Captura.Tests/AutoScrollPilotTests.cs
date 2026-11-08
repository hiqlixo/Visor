using Captura.Scrolling;

namespace Captura.Tests;

/// <summary>
/// As decisões da rolagem automática com quadros de mentira: página que rola e termina, página que
/// não rola, encaixe perdido no meio e o ajuste do giro da roda.
/// </summary>
public class AutoScrollPilotTests
{
    private const int Band = 1000;

    [Fact]
    public void ScrollsAdaptsTheWheelAndFinishesAtTheEndOfThePage()
    {
        var pilot = new AutoScrollPilot(Band);
        Assert.Equal(120, pilot.Delta);
        var steps = new List<PilotStep>();
        // Cada giro de 120 rola 600 linhas (como o Chrome numa janela alta): o giro seguinte encolhe,
        // no máximo pela metade de cada vez, até mirar ~35% da faixa.
        for (var tick = 0; tick < 12; tick++)
        {
            var wheel = steps.LastOrDefault(s => s.Action == PilotAction.WheelDown);
            var shift = wheel.Action == PilotAction.WheelDown && steps.Count % 3 == 1 ? wheel.Delta * 5 : 0;
            steps.Add(pilot.Step(shift > 0 ? StitchOutcome.Added : StitchOutcome.NoChange, shift, Band));
        }
        var deltas = steps.Where(s => s.Action == PilotAction.WheelDown).Select(s => s.Delta).ToList();
        Assert.Equal(120, deltas[0]);
        Assert.Equal(70, deltas[^1]);             // 350 linhas ÷ 5 por unidade
        Assert.All(deltas.Zip(deltas.Skip(1)), pair => Assert.True(pair.Second >= pair.First / 2));

        // Parou de mudar depois de ter rolado: fim da página.
        PilotStep last = default;
        for (var tick = 0; tick < AutoScrollPilot.StillTicksAtEnd; tick++)
            last = pilot.Step(StitchOutcome.NoChange, 0, Band);
        Assert.Equal(PilotAction.Finish, last.Action);
    }

    [Fact]
    public void APageThatNeverScrollsIsNotTheEnd()
    {
        var pilot = new AutoScrollPilot(400);
        Assert.Equal(60, pilot.Delta);
        var steps = new List<PilotStep>();
        for (var tick = 0; tick < 2 * AutoScrollPilot.StillTicksAtEnd; tick++)
            steps.Add(pilot.Step(StitchOutcome.NoChange, 0, 400));
        // Antes de desistir, tenta um "clique" inteiro (há programas que só rolam assim)…
        var retry = steps[AutoScrollPilot.StillTicksAtEnd - 1];
        Assert.Equal(PilotAction.WheelDown, retry.Action);
        Assert.Equal(120, retry.Delta);
        // …e depois avisa, sem concluir uma "captura" de um quadro só.
        Assert.Equal(PilotAction.Stop, steps[^1].Action);
        Assert.Contains("não rolou", steps[^1].Message);
        Assert.DoesNotContain(steps, s => s.Action == PilotAction.Finish);
    }

    [Fact]
    public void LostStopsGoingDownBacksUpAndGivesUpWithAMessage()
    {
        var pilot = new AutoScrollPilot(Band);
        pilot.Step(StitchOutcome.Added, 300, Band);
        pilot.Step(StitchOutcome.Added, 300, Band);
        var lost = new List<PilotStep>();
        for (var tick = 0; tick < 25 && (lost.Count == 0 || lost[^1].Action != PilotAction.Stop); tick++)
            lost.Add(pilot.Step(StitchOutcome.Lost, 0, Band));
        Assert.DoesNotContain(lost, s => s.Action == PilotAction.WheelDown);   // não desce mais perdido
        var backs = lost.Where(s => s.Action == PilotAction.WheelUp).ToList();
        Assert.True(backs.Count >= 3, "volta um pouco para cima de tempos em tempos");
        Assert.Equal(PilotAction.Stop, lost[^1].Action);
        Assert.Contains("encaixe", lost[^1].Message);
    }

    [Fact]
    public void FindingThePageAgainResumesScrolling()
    {
        var pilot = new AutoScrollPilot(Band);
        pilot.Step(StitchOutcome.Added, 300, Band);
        pilot.Step(StitchOutcome.Lost, 0, Band);
        pilot.Step(StitchOutcome.Lost, 0, Band);
        Assert.Equal(PilotAction.WheelUp, pilot.Step(StitchOutcome.Lost, 0, Band).Action);
        pilot.Step(StitchOutcome.ScrolledBack, 0, Band); // voltou além do último quadro: reencontrou
        var next = Enumerable.Range(0, 3).Select(_ => pilot.Step(StitchOutcome.Added, 40, Band)).ToList();
        Assert.Contains(next, s => s.Action == PilotAction.WheelDown);
    }

    [Fact]
    public void OneLostFrameThenStillFramesDoesNotStallThePilot()
    {
        // Um anúncio piscou num quadro (perdido) e depois a página voltou a bater com o último aceito:
        // antes o piloto ficava esperando para sempre, sem girar nem desistir.
        var pilot = new AutoScrollPilot(Band);
        pilot.Step(StitchOutcome.Added, 300, Band);
        pilot.Step(StitchOutcome.Lost, 0, Band);
        var next = Enumerable.Range(0, 30).Select(_ => pilot.Step(StitchOutcome.NoChange, 0, Band)).ToList();
        Assert.Contains(next, s => s.Action == PilotAction.WheelDown);
        Assert.DoesNotContain(next, s => s.Action == PilotAction.WheelUp);
        Assert.Contains(next, s => s.Action == PilotAction.Finish); // rolou e parou: fim da página
    }

    [Fact]
    public void ASmallWheelThatMovesNothingBecomesAWholeNotch()
    {
        var pilot = new AutoScrollPilot(Band);
        // Rolou muito por unidade: o giro encolhe.
        pilot.Step(StitchOutcome.NoChange, 0, Band);
        pilot.Step(StitchOutcome.NoChange, 0, Band);
        Assert.Equal(PilotAction.WheelDown, pilot.Step(StitchOutcome.NoChange, 0, Band).Action);
        pilot.Step(StitchOutcome.Added, 1200, Band);
        pilot.Step(StitchOutcome.NoChange, 0, Band);
        var smaller = pilot.Step(StitchOutcome.NoChange, 0, Band);
        Assert.True(smaller.Delta < 120);
        // Esse giro menor não mexeu nada (o programa só rola com cliques inteiros): volta a 120.
        pilot.Step(StitchOutcome.NoChange, 0, Band);
        pilot.Step(StitchOutcome.NoChange, 0, Band);
        Assert.Equal(120, pilot.Step(StitchOutcome.NoChange, 0, Band).Delta);
    }
}
