namespace Captura.Scrolling;

internal enum PilotAction
{
    Wait,
    WheelDown,
    WheelUp,
    Finish,
    Stop,
}

/// <param name="Delta">Quanto girar a roda (120 = um "clique").</param>
/// <param name="Message">Por que parou (só com <see cref="PilotAction.Stop"/>).</param>
internal readonly record struct PilotStep(PilotAction Action, int Delta = 0, string? Message = null);

/// <summary>
/// As decisões da rolagem automática, separadas do Windows para poder testar com quadros falsos.
/// A cada quadro diz o que fazer: girar a roda, esperar, voltar um pouco, concluir ou desistir.
///
/// - Gira a cada 3 quadros (~240 ms) e ajusta o giro para rolar ~35% da faixa que rola: cada página
///   rola uma quantidade diferente por "clique" (o Chrome rola uma fração da altura dela).
/// - Perdeu o encaixe (pulou mais do que a faixa, ou algo carregou no meio): para de descer e, a cada
///   3 quadros perdidos, volta meio giro para cima, com giros menores dali em diante. Se não reencontra
///   em ~1,6 s, desiste com um aviso (antes ele continuava descendo para sempre).
/// - ~1,1 s parado depois de ter rolado é o fim da página. Parado sem nunca ter rolado não é fim: tenta
///   um "clique" inteiro (há programas que só rolam assim) e, se nada mudar, avisa que a página não rolou.
/// </summary>
internal sealed class AutoScrollPilot
{
    public const int TicksPerWheel = 3;
    public const int StillTicksAtEnd = 14;
    private const int LostTicksPerBackup = 3;
    private const int LostTicksToGiveUp = 20;
    private const int WholeNotch = 120;
    private const int MinDelta = 30;
    private const int MaxDelta = 480;
    private const double Target = 0.35;

    private int _ticks;
    private int _stillTicks;
    private int _lostTicks;
    private int _scrolled;        // quantas linhas rolaram desde que a rolagem automática começou
    private int _movedSinceWheel;
    private int _lastDelta;
    private bool _triedWholeNotch;

    public AutoScrollPilot(int bandHeight) => Delta = bandHeight > 600 ? WholeNotch : WholeNotch / 2;

    /// <summary>Quanto o próximo giro vai girar.</summary>
    public int Delta { get; private set; }

    /// <summary>Depois de cada quadro: o que aconteceu com ele e quanto rolou (se foi aceito).</summary>
    public PilotStep Step(StitchOutcome outcome, int shift, int bandHeight)
    {
        _ticks++;
        switch (outcome)
        {
            case StitchOutcome.Full:
                return new PilotStep(PilotAction.Finish);
            case StitchOutcome.Added:
                _scrolled += shift;
                _movedSinceWheel += shift;
                _stillTicks = 0;
                _lostTicks = 0;
                break;
            case StitchOutcome.ScrolledBack:
                // Voltou além do último quadro aceito (depois de um giro para cima): reencontrou; segue descendo.
                _stillTicks = 0;
                _lostTicks = 0;
                break;
            case StitchOutcome.Lost:
                _stillTicks = 0;
                _lostTicks++;
                break;
            default:
                // O quadro bate de novo com o último aceito: se estava perdido, reencontrou. Sem zerar, um
                // único quadro perdido (um anúncio piscando) deixava o piloto esperando para sempre (ou
                // voltando para cima a cada quadro), sem nunca desistir.
                _stillTicks++;
                _lostTicks = 0;
                break;
        }

        if (_lostTicks > 0)
        {
            if (_lostTicks >= LostTicksToGiveUp)
                return new PilotStep(PilotAction.Stop, Message: "Perdeu o encaixe: role um pouco para cima com a roda até a altura voltar a crescer, depois continue ou conclua");
            if (_lostTicks % LostTicksPerBackup != 0)
                return new PilotStep(PilotAction.Wait);
            var back = Math.Max(MinDelta, Math.Max(Delta, _lastDelta) / 2);
            Delta = Math.Max(MinDelta, Delta / 2);
            _movedSinceWheel = 0;
            _lastDelta = 0; // o próximo giro para baixo não serve de medida
            return new PilotStep(PilotAction.WheelUp, back);
        }

        if (_stillTicks >= StillTicksAtEnd)
        {
            if (_scrolled > 0)
                return new PilotStep(PilotAction.Finish); // rolou e parou: fim da página
            if (!_triedWholeNotch)
            {
                _triedWholeNotch = true;
                _stillTicks = 0;
                Delta = Math.Max(Delta, WholeNotch);
                _lastDelta = Delta;
                return new PilotStep(PilotAction.WheelDown, Delta);
            }
            return new PilotStep(PilotAction.Stop, Message: "A página não rolou: deixe o mouse sobre a área que rola (clique nela antes) e tente de novo");
        }

        if (_ticks % TicksPerWheel != 0)
            return new PilotStep(PilotAction.Wait);
        if (_lastDelta > 0)
        {
            if (_movedSinceWheel > 0)
            {
                var perUnit = _movedSinceWheel / (double)_lastDelta;
                var wanted = (int)(bandHeight * Target / perUnit);
                Delta = Math.Clamp(wanted, Math.Max(MinDelta, Delta / 2), Math.Min(MaxDelta, Delta * 2));
            }
            else if (Delta < WholeNotch && _scrolled > 0)
            {
                // Um giro pequeno que não rolou nada: o programa pode só rolar com "cliques" inteiros.
                Delta = WholeNotch;
            }
        }
        _lastDelta = Delta;
        _movedSinceWheel = 0;
        return new PilotStep(PilotAction.WheelDown, Delta);
    }
}
