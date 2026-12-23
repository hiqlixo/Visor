<div align="center">

<img src="docs/imagens/logo.png" alt="" width="96">

# Visor

**Capture a tela, anote e esconda dados em segundos, no Windows 11.**<br>
Grátis, de código aberto, sem conta e sem nenhuma conexão com a internet.

[![Versão](https://img.shields.io/github/v/release/hiqlixo/visor?label=vers%C3%A3o&color=5465F0)](https://github.com/hiqlixo/visor/releases/latest)
[![Testes no Windows](https://github.com/hiqlixo/visor/actions/workflows/testes.yml/badge.svg?branch=main)](https://github.com/hiqlixo/visor/actions/workflows/testes.yml)
![Windows 11, 64 bits](https://img.shields.io/badge/Windows%2011-64%20bits-5465F0)
[![Licença MIT](https://img.shields.io/badge/licen%C3%A7a-MIT-5465F0)](LICENSE)

### [⬇ Baixar para Windows](https://github.com/hiqlixo/visor/releases/latest)

[Recursos](#recursos) · [Instalar](#instalar) · [Atalhos](#atalhos) · [Privacidade](#privacidade) · [Guia completo](docs/guia.md)

<img src="docs/imagens/visor.gif" alt="Uma captura do começo ao fim: a seleção da área, a miniatura no canto, o editor com seta, texto e tarja, e a imagem colada numa conversa" width="840">

</div>

O Visor fica na bandeja, perto do relógio. Um atalho congela a tela, você escolhe a área, e a imagem já está copiada e salva. Se quiser anotar, a miniatura no canto abre o editor. Foi inspirado no [Shottr](https://shottr.cc/), do macOS.

## Recursos

### Seleção que acerta o pixel

O Visor reconhece cartões, botões e campos em volta do mouse: um clique captura a caixa marcada, e a roda passa para a maior. Para o ajuste fino, há lupa, zoom de 10×, setas de 1 px e ponteiro lento.

![Seleção: o cartão reconhecido, a roda que aumenta a área, o zoom de 10 vezes e o arrasto com a lupa](docs/imagens/selecao.gif)

### Editor rápido, com tarja de verdade

Seta que entorta, formas, texto, caneta, marca-texto, contador, holofote e lupa, cada um numa tecla. A tarja cobre os dados com uma cor só, e nada do original fica na imagem salva. Reabra a captura depois e as anotações continuam editáveis.

![Editor: seta curva, retângulo, etiqueta, contadores numerados e tarja nos dados da reserva](docs/imagens/anotar.gif)

### A página inteira numa imagem

Marque a área e role, ou deixe rolar sozinho. O Visor costura a página inteira, sem repetir cabeçalho nem barra de rolagem.

![Captura com rolagem: a página rola à esquerda e a imagem costurada cresce à direita](docs/imagens/rolagem.gif)

### Texto e tabelas de qualquer coisa na tela

O OCR do Windows lê português e inglês, no próprio PC. Com **T**, uma tabela vai para o Excel ou o Word com as colunas no lugar. O mesmo atalho lê QR code.

![Uma tabela da tela, selecionada e colada numa planilha](docs/imagens/tabela.gif)

### GIF e vídeo, com som

Grave um pedaço da tela em GIF ou em MP4 com o som do computador e, se quiser, o microfone. No editor, dá para apagar, duplicar e mudar o tempo de cada quadro do GIF.

![Gravação de uma área da tela em GIF, com o painel de tempo e tamanho](docs/imagens/gravar.gif)

### Desenhar ao vivo na tela

Risque por cima de qualquer programa numa aula ou reunião. O desenho aparece no compartilhamento de tela e, se você quiser, some sozinho, como uma caneta laser.

![Riscos coloridos por cima de uma página, apagados com Esc](docs/imagens/desenhar.gif)

### Quadro branco

Um quadro sem bordas para juntar capturas, notas, setas e rabiscos, com as mesmas ferramentas do editor. Grava sozinho.

![Quadro branco: uma captura colada, uma seta, uma nota adesiva e um traço de caneta](docs/imagens/quadro.gif)

### Moldura para publicar

Um **F** põe fundo, sombra, cantos arredondados e a proporção que a publicação pede.

![A mesma captura com seis fundos de moldura](docs/imagens/moldura.gif)

### E mais

- **Capturas recentes:** clique no ícone da bandeja para ver, buscar, arrastar e reabrir tudo.
- **Visualizador:** abre PNG, JPEG, GIF, WebP, HEIC, AVIF e JPEG XL, gira JPEG sem perder qualidade e remove a localização das fotos.
- **Converter e juntar em PDF:** várias imagens de uma vez, também pelo "Enviar para" do Explorer.
- **Pré-visualização com Espaço** no Explorer, como o Quick Look do Mac (desligada de fábrica).
- **Conta-gotas, régua** e fixar um pedaço da tela por cima das janelas.

<table>
  <tr>
    <td width="50%"><img src="docs/imagens/recentes.png" alt="Capturas recentes, separadas por dia"></td>
    <td width="50%"><img src="docs/imagens/visualizador.png" alt="Uma foto no visualizador, com o painel de informações"></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/imagens/lote.png" alt="Converter ou juntar várias imagens em PDF"></td>
    <td width="50%"><img src="docs/imagens/configuracoes.png" alt="Janela de configurações"></td>
  </tr>
</table>

O [guia completo](docs/guia.md) explica cada função.

## Instalar

1. Baixe o **`Visor-<versão>-instalador.exe`** na [versão mais recente](https://github.com/hiqlixo/visor/releases/latest), em "Assets".
2. Abra o arquivo. O Windows avisa "O Windows protegeu o computador", porque o Visor não tem assinatura digital paga: clique em **Mais informações → Executar assim mesmo**.
3. Avance o instalador. Ele não pede senha de administrador, e o .NET já vai junto.
4. O ícone do Visor aparece perto do relógio (ou na setinha **^** da bandeja).

**Requisito:** Windows 11 de 64 bits. O instalador aceita o Windows 10, mas o Visor não é testado nele.

<details>
<summary><b>O antivírus reclamou</b></summary>
<br>

Um programa novo, sem assinatura, que tira prints, registra atalhos e usa a área de transferência pode ser confundido com um programa espião pela heurística de alguns antivírus. Em 30/11/2026, o Kaspersky apagou o Visor como `VHO:Trojan.Win32.Sdum.gen`. É um falso positivo, e o código está todo aqui para conferir.

- Restaure o arquivo da quarentena e crie uma exclusão para a pasta `%LOCALAPPDATA%\Programs\Visor`.
- Se puder, mande o arquivo ao fabricante como falso positivo (no Kaspersky: [opentip.kaspersky.com](https://opentip.kaspersky.com/) → "Submit to reanalyze").
- O SHA-256 do instalador está nas notas de cada versão.

Com o Controle Inteligente de Aplicativos do Windows ligado, o Windows bloqueia o instalador sem dar opção.

</details>

<details>
<summary><b>Atualizar</b></summary>
<br>

O Visor não usa a internet, então não avisa quando sai versão nova. Confira nas [Releases](https://github.com/hiqlixo/visor/releases) quando quiser e rode o instalador novo por cima: as configurações ficam.

</details>

<details>
<summary><b>Desinstalar</b></summary>
<br>

Configurações do Windows → Aplicativos → Visor → Desinstalar. As capturas continuam na pasta Imagens.

</details>

## Atalhos

| Atalho | O que faz |
| --- | --- |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>2</kbd> ou <kbd>PrtSc</kbd> | Capturar uma área |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>1</kbd> | Tela inteira |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>3</kbd> | Repetir a última área |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>4</kbd> | Copiar texto, tabela ou QR code da tela |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>5</kbd> / <kbd>6</kbd> | Conta-gotas / régua |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>7</kbd> | Captura com rolagem |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>8</kbd> / <kbd>9</kbd> | Abrir a imagem copiada / a última captura |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>0</kbd> | Desenhar na tela |
| <kbd>Shift</kbd> <kbd>PrtSc</kbd> | Gravar vídeo (de novo, para) |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>PrtSc</kbd> | Gravar GIF (de novo, para) |

Todos mudam nas Configurações. Se outro programa já usa um deles, o Visor avisa. Para liberar o <kbd>PrtSc</kbd>, desligue "Usar a tecla Print Screen para abrir a captura de tela" em Configurações do Windows → Acessibilidade → Teclado.

## Privacidade

- **Nenhuma conexão.** O Visor não envia nada, não procura atualizações e não tem telemetria nem conta. Um [teste automático](tests/Visor.Tests/NoNetworkTests.cs) reprova qualquer código de rede.
- **Tudo no seu PC.** As capturas ficam em Imagens\Capturas; as configurações, na pasta do programa.
- **Tarja que não volta.** A tarja apaga os pixels de baixo no arquivo salvo. Pixelizar e desfocar também existem, mas são efeitos visuais: um texto curto pode ser recuperado.
- **Cuidado ao apagar.** Para as anotações continuarem editáveis, a captura original fica guardada na pasta do programa, só no seu PC, nas 30 edições mais recentes. Dá para desligar em Configurações.

## Desenvolver

C# e WPF no .NET 10, sem DLL nativa de terceiros.

```powershell
dotnet build Visor.slnx
dotnet test Visor.slnx
```

A [página de desenvolvimento](docs/desenvolvimento.md) tem a estrutura do código, o instalador e como refazer estas imagens. As animações daqui são as telas de verdade do Visor, gravadas pelo codificador de GIF dele.

## Licença

[MIT](LICENSE): use, copie e modifique, mantendo o aviso de copyright. O Visor vem como está, sem garantia nem suporte.

Feito com o Claude Code.
