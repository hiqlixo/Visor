# Visor

Captura de tela, editor e visualizador de imagens para o Windows 11, inspirado no Shottr do macOS. Fica na bandeja perto do relógio: um atalho tira o print, você anota em segundos e arrasta para o WhatsApp, o e-mail ou onde quiser. Grátis, sem conta, sem propaganda e sem mandar nada seu para a internet.

![O editor do Visor com um print anotado: seta curva, retângulo, etiqueta, contadores e os dados da reserva desfocados](docs/imagens/editor.png)

## Baixar e instalar

1. Baixe o **`Visor-<versão>-instalador.exe`** na [página da versão mais recente](https://github.com/hiqlixo/visor/releases/latest) (em "Assets").
2. Abra o arquivo. Como o Visor não tem assinatura digital paga, o Windows avisa "O Windows protegeu o computador": clique em **Mais informações → Executar assim mesmo**.
3. Avance o instalador. Não pede senha de administrador nem precisa instalar mais nada (o .NET vai junto). Se quiser, deixe marcado "Iniciar o Visor com o Windows".
4. Pronto: o ícone do Visor aparece perto do relógio (se não aparecer, está na setinha ^ da bandeja; dá para arrastá-lo para fora).

Feito para o Windows 11 de 64 bits (o instalador aceita o Windows 10, mas o Visor não é testado nele). Desde a 2.12.0, o Visor se atualiza sozinho: uma vez por dia pergunta ao GitHub se há versão nova, sem enviar nada seu, baixa o instalador, confere o arquivo e instala quando o PC está parado e nenhuma janela do Visor está aberta (ele fecha e abre de novo em alguns segundos). Para não esperar, use **Atualizar para a…** no menu da bandeja. Em Configurações → Sistema dá para escolher só o aviso ou nada. Quem tem uma versão anterior precisa rodar o instalador novo por cima uma vez: as configurações ficam. Para desinstalar: Configurações do Windows → Aplicativos → Visor → Desinstalar (as capturas ficam na pasta Imagens).

**Se o antivírus reclamar:** um programa novo, sem assinatura, que tira prints da tela, registra atalhos de teclado e usa a área de transferência pode ser confundido com um programa espião pela heurística de alguns antivírus (em 30/11/2026 o Kaspersky apagou o Visor como `VHO:Trojan.Win32.Sdum.gen`). É um falso positivo, e o código está todo aqui para conferir. Restaure o arquivo da quarentena, crie uma exclusão para a pasta `%LOCALAPPDATA%\Programs\Visor` e, se puder, mande o arquivo ao fabricante como falso positivo (no Kaspersky: [opentip.kaspersky.com](https://opentip.kaspersky.com/) → "Submit to reanalyze"). Com o Controle Inteligente de Aplicativos do Windows ligado, o Windows bloqueia o instalador sem dar opção.

### Primeiros passos

| Atalho | O que faz |
| --- | --- |
| **Ctrl+Shift+2** (ou PrtSc) | Seleciona uma área da tela e tira o print |
| **Ctrl+Shift+1** | Tela inteira (do monitor onde está o mouse) |
| **Ctrl+Shift+4** | Copia o texto de um pedaço da tela (OCR) ou lê um QR code |
| **Ctrl+Shift+7** | Print com rolagem (a página inteira) |
| **Shift+PrtSc** / **Ctrl+Shift+PrtSc** | Grava a tela em vídeo MP4 / em GIF (o atalho de novo para) |
| **Ctrl+Shift+0** | Liga e desliga o desenho na tela |

- O print vai direto para a área de transferência (é só colar com Ctrl+V) e é salvo em **Imagens\Capturas**. Uma miniatura aparece no canto: clique para abrir o editor ou arraste para outro programa.
- Para usar o PrtSc no Visor, desligue o da Ferramenta de Captura: Configurações do Windows → Acessibilidade → Teclado → "Usar a tecla Print Screen para abrir a captura de tela". Se outro programa estiver com um atalho, o Visor avisa perto do relógio, e dá para trocar qualquer atalho nas Configurações do Visor.
- Clique esquerdo no ícone da bandeja abre as capturas recentes; o direito abre o menu, com as **Configurações** (atalhos, pasta, formato, o que acontece depois do print).
- No editor, as letras escolhem a ferramenta (A seta, R retângulo, T texto, H marca-texto, P esconder dados, C recortar, N contador) e os números de 2 a 6, a cor. Fechar o editor copia a imagem anotada e grava ela no arquivo da captura.

## Capturar

![Seleção de área sobre a tela congelada, com o tamanho e a lupa](docs/imagens/selecao.png)

- Área (Ctrl+Shift+2, ou PrtSc se estiver livre), sobre a tela congelada, com lupa (L esconde) e tamanho em pixels. A seleção reconhece as caixas em volta do mouse (um botão, um campo, um cartão): um clique pega a área marcada, e a roda do mouse passa para as maiores, a janela inteira e a tela. Para acertar a borda: setas ou WASD andam 1 px, Z segurado amplia a tela 10× e Ctrl segurado deixa o ponteiro 4× mais lento.
- Tela inteira (Ctrl+Shift+1) do monitor onde está o mouse (ou de todos juntos, nas configurações), repetir a última área (Ctrl+Shift+3), a janela da frente e com atraso.
- Captura com rolagem (Ctrl+Shift+7): você rola ou ela rola sozinha, e costura a página inteira.
- Gravar a tela em GIF (Ctrl+Shift+PrtSc) ou em vídeo MP4 (Shift+PrtSc): seleciona a área, grava com o ponteiro do mouse, pausa e para pelo painel (ou o atalho de novo). O arquivo vai para a pasta das capturas (na do mês) e para a área de transferência, pronto para colar num chat. O vídeo leva o som do computador (jogo, vídeo, chamada) e, se você ligar nas configurações, o microfone; o botão do alto-falante no painel tira e devolve o som. O GIF não tem som. O GIF é feito pelo próprio Visor e o MP4 pelo codificador do Windows, sem ffmpeg.
- Desenhar na tela ao vivo (Ctrl+Shift+0 liga e desliga o modo): arraste para riscar por cima de qualquer programa, e o risco fica enquanto você usa o PC. No modo, Esc apaga tudo, Ctrl+Z desfaz, 1 a 6 trocam a cor e a roda do mouse, a espessura; nas configurações, o risco pode sumir sozinho, como uma caneta laser. Aparece nos prints, nas gravações e no compartilhamento de tela.
- Texto da tela por OCR, em português e inglês, e QR codes (Ctrl+Shift+4). Com **T** na seleção, copia uma **tabela** com as colunas separadas, para colar no Excel ou no Word (no editor, Ctrl+Shift+T).
- Conta-gotas (Ctrl+Shift+5), régua (Ctrl+Shift+6) e fixar uma área na tela.
- Com jogo em tela cheia, captura a tela inteira em silêncio.

## Depois de capturar

![Capturas recentes, separadas por dia, com as funções do menu ao lado](docs/imagens/recentes.png)

- Miniatura no canto: arraste para o WhatsApp ou o Chrome, clique para abrir no editor, fixe na tela ou salve onde quiser.
- **Capturas recentes:** clique esquerdo no ícone da bandeja (o direito abre o menu). Os GIFs e vídeos gravados aparecem junto, com um selo e a duração. Clique abre no editor, arrastar solta em outro app, e o botão Limpar esvazia a lista sem apagar nada. Ao lado ficam as funções do menu, como no ShareX: escolher uma captura tira a janela da frente, e ela volta quando a captura termina. A busca (Ctrl+F) olha a pasta inteira, pelo nome e pela data; com **Procurar pelo texto das capturas** ligado nas configurações, acha também o que está escrito nas imagens. O texto é lido e guardado só no seu PC, e desligar apaga.
- Ctrl+Shift+8 abre a imagem copiada no editor; Ctrl+Shift+9, a última captura.

## Editor

![Anotando: seta que entorta, retângulo, etiqueta, contadores e desfoque só das letras](docs/imagens/anotar.gif)

- Seta (reta, curva ou de duas pontas), linha, retângulo e elipse (contorno, cheio ou translúcido), caneta, texto com estilos e fontes, marca-texto, contador, holofote e lupa (um círculo que amplia o que está embaixo, 1,5× a 3×).
- Ponteiro do mouse: a posição e a imagem do ponteiro ficam gravadas em cada captura, e Ctrl+M (ou o botão da seta na barra de baixo) mostra ou esconde ele no lugar em que estava; depois ele move e muda de tamanho como as anotações. Nas configurações, "Pôr o ponteiro do mouse nas capturas" já entrega a captura com ele. A ferramenta do ponteiro (U) põe uma seta desenhada onde você clicar: branca, preta, colorida ou com o anel do clique.
- Esconder dados: tarja de uma cor só (o padrão, e a forma segura), pixelizar ou desfocar, também só as letras (o fundo continua nítido); borracha inteligente. Pixelizar e desfocar são efeitos visuais: um texto curto pode ser recuperado.
- Imprimir a imagem editada (Ctrl+P ou o botão da impressora), centralizada numa página.
- Várias anotações de uma vez: Shift + clique soma, Ctrl+A pega todas, e mover, recolorir, mudar o tamanho, apagar e duplicar valem para todas; as setas do teclado as movem 1 px.
- Copiar, colar e duplicar anotações (Ctrl+C/Ctrl+V, Ctrl+D, Alt + arrastar), também entre o editor e o quadro branco; cores próprias e conta-gotas (Tab); desfazer sem limite.
- Ctrl+B leva a imagem para o quadro branco, com as anotações soltas por cima, ainda editáveis.
- Ctrl + clique com o retângulo, o marca-texto, o esconder, o holofote, o recorte ou a seleção pega sozinho a área de uma cor em volta do clique (um botão, um campo, um cartão).
- Desenhe para fora da imagem (seta, texto, contador): a tela cresce até o desenho, com a cor da borda da imagem. Ctrl+Shift+E achata as anotações na imagem.
- Tamanho da letra na barra do texto: digite o número, escolha na lista ou use − e + (Ctrl+Shift+< e Ctrl+Shift+>, como no Word), também no quadro branco.
- Imagens coladas por cima de outras com opacidade de 75%, 50% ou 25%, para comparar duas capturas. Shift+Tab copia o código da cor sob o mouse e Ctrl+2 amplia no trecho marcado.
- Com a ferramenta de texto, arrastar um texto move e clicar edita; puxar os lados da caixa muda a largura e as linhas quebram sozinhas, como no PowerPoint, e puxar os cantos muda o tamanho da letra; a caixa de digitação tem as mesmas alças e uma para mover, sem confirmar.
- Teclas das ferramentas nas configurações (de fábrica, as letras do Shottr e o 1 na seleção). "Salvar e fechar" grava, copia a imagem editada e fecha; Ctrl+S só grava.
- Fechar o editor de uma captura copia a imagem editada e salva no arquivo dela (dá para trocar nas configurações).
- Reabrir uma captura (pelas recentes ou Ctrl+Shift+9) traz as anotações de volta, ainda editáveis: dá para corrigir um erro de digitação numa etiqueta sem refazer o print. Ficam guardadas as 30 capturas editadas mais recentes.

**Trecho e texto:** com a seleção (V), arraste sobre uma parte da imagem. Ctrl+C copia só ela, Enter recorta e Ctrl+Shift+C lê o texto dela, com as linhas quebradas no meio da frase já juntas.

![Marcando um trecho e copiando o texto dele](docs/imagens/trecho.gif)

**Moldura:** fundo em degradê (ou a própria imagem desfocada), cantos arredondados, sombra e proporção, para mandar ou pôr numa aula.

![Um recorte da tabela com moldura em degradê](docs/imagens/moldura.png)

## Quadro branco

Um quadro sem bordas para organizar ideias em volta das capturas, no espírito do tldraw (bandeja → "Quadro branco" ou `Visor.exe board`).

![O quadro branco com capturas, notas adesivas, seta, texto e caneta](docs/imagens/quadro.png)

- Caneta, marca-texto, borracha, seta (com uma, duas ou nenhuma ponta), retângulo, elipse (contorno, translúcido ou cheio), texto com os mesmos estilos do editor e nota adesiva, nas cores e espessuras da barra. As teclas são as mesmas do editor.
- Cole uma captura com Ctrl+V ou arraste imagens (e a miniatura da captura) para dentro; clique direito numa imagem abre ela no editor.
- Roda rola, Shift+roda vai para o lado, Ctrl+roda dá zoom; Espaço + arrastar, o botão do meio ou a mão (H) movem o quadro. Ctrl+0 mostra tudo.
- Seleção por área, Shift+clique, Alt + arrastar duplica, alças para mudar o tamanho, ] e [ trazem para a frente e mandam para trás, desfazer sem limite.
- Grava sozinho num arquivo .quadro (na pasta Quadros, dentro da pasta das capturas), com as imagens dentro dele. "Novo quadro" começa outro sem perder o anterior; "Copiar" e "Exportar" tiram uma imagem PNG do quadro ou da seleção.

## Visualizador

![Uma foto aberta no visualizador, com o painel de informações](docs/imagens/visualizador.png)

- Abre qualquer imagem do PC (PNG, JPEG, GIF animado, WebP, HEIC, AVIF, JPEG XL) e percorre a pasta com ← e →.
- GIF animado continua tocando enquanto você edita: a barra de quadros embaixo apaga, duplica, inverte e muda o tempo de cada quadro, e cada anotação pode aparecer em todos os quadros ou só em alguns. Salvar como .gif grava todos.
- Gira JPEG sem perder qualidade; ajustes (automático, brilho, contraste, modo Documento); informações da foto e remover a localização.
- Cada formato tem o próprio ícone, que o Windows mostra nos arquivos dos tipos em que o Visor é o app padrão (Configurações → Aplicativos → Aplicativos padrão → Visor):

![Os ícones de PNG, JPG, GIF, WebP, HEIC, HEIF, AVIF, JPEG XL, BMP, TIFF e ICO](docs/imagens/icones.png)

- **Espaço pré-visualiza**, como o Quick Look do Mac: com um arquivo selecionado no Explorer ou na área de trabalho, Espaço mostra a imagem (GIF animado também), o vídeo (toca ali mesmo), o PDF ou o texto sem abrir nenhum programa, e as setas passam para o próximo; Espaço ou Esc fecha, Enter abre. Outros arquivos mostram a miniatura do Windows, o tipo e o tamanho. Vale também nas capturas recentes (a que está sob o mouse) e no converter/PDF. No Explorer vem desligado: ligue em Configurações → Sistema.
- Converte várias imagens de uma vez e junta em PDF (também pelo "Enviar para" do Explorer):

![Converter ou juntar várias imagens em PDF](docs/imagens/lote.png)

## Bandeja e configurações

<table>
  <tr>
    <td valign="top"><img src="docs/imagens/bandeja.png" alt="Menu da bandeja com os atalhos" width="300"></td>
    <td valign="top"><img src="docs/imagens/configuracoes.png" alt="Janela de configurações" width="480"></td>
  </tr>
</table>

Tudo muda na hora, sem botão de salvar: o que acontece depois de cada captura, a pasta (com uma subpasta por mês, como `2026-12`, que dá para desligar), o nome do arquivo (com a data, a hora e o programa que estava na frente) e o formato (PNG, o padrão, ou JPEG, bem menor, com a qualidade escolhida), pôr o ponteiro do mouse nas capturas, os atalhos (gravados apertando a combinação) e as teclas das ferramentas do editor, o que fechar o editor faz, a suavização da caneta, o idioma do OCR, a busca pelo texto das capturas, os quadros por segundo e o som das gravações, a cor, a espessura e a caneta laser do desenho na tela, o Espaço no Explorer e iniciar com o Windows.

## Desenvolver

Precisa do SDK do .NET 10.

- Compilar: `dotnet build Visor.slnx`
- Testes: `dotnet test Visor.slnx` (xUnit; as janelas abrem fora da tela e nada mexe no mouse nem no teclado de quem usa o PC)
- Refazer as imagens deste README (as janelas de verdade, desenhadas fora da tela):

  ```powershell
  $env:VISOR_README_IMAGES = "1"; dotnet test Visor.slnx --filter ReadmeImages
  ```

  Ou no GitHub: Actions → "Imagens do README" (roda sozinho quando o gerador muda e grava as imagens na branch).

- Instalar a versão compilada no próprio PC: `powershell -ExecutionPolicy Bypass -File tools\publicar.ps1`. Compila, pede para o Visor aberto fechar (nunca mata o processo), instala em `%LOCALAPPDATA%\Programs\Visor` (a mesma pasta do instalador, com o .NET junto), cria os atalhos no Menu Iniciar e no "Enviar para" e abre o app.
- Gerar o instalador (também precisa do Inno Setup 6: `winget install --id JRSoftware.InnoSetup -e --scope user`): `powershell -ExecutionPolicy Bypass -File tools\gerar-instalador.ps1`. Ele sai em `dist\`, fora do git.
- Publicar uma versão: em Actions → "Gerar o instalador" → Run workflow. O GitHub compila o instalador da versão do `Visor.csproj` e cria a versão (tag `v<versão>`) com ele em Releases.
- As configurações ficam em `%LOCALAPPDATA%\Programs\Visor\dados\settings.json` (a janela de Configurações grava ali).
- Decisões, comandos e o histórico de cada fase: [CLAUDE.md](CLAUDE.md)
- Roteiro de testes à mão: [TESTES-MANUAIS.md](TESTES-MANUAIS.md)

Até a versão 1.9.4 o projeto se chamava **Captura** por dentro (`Captura.exe`, `Programs\Captura`, namespace e registro). Desde a 2.0.0 é Visor em tudo; o instalador e o `publicar.ps1` levam as configurações da pasta antiga para a nova e desfazem os registros da versão anterior.

## Estrutura

| Pasta | O que tem |
| --- | --- |
| `src/Visor/Capture`, `Selection` | Captura da tela e a seleção de área sobre a tela congelada |
| `src/Visor/Scrolling` | Captura com rolagem: costura dos quadros e a rolagem automática |
| `src/Visor/Recording` | Gravar a tela: GIF escrito à mão, MP4 pelo Media Foundation do Windows |
| `src/Visor/Ink` | Desenhar ao vivo na tela (o modo do Ctrl+Shift+0) |
| `src/Visor/Editor` | Editor e visualizador: anotações, moldura, ajustes, arquivos |
| `src/Visor/Annotating` | O que o editor e o quadro dividem: copiar e colar anotações, a caixa de texto, a barra de estilo |
| `src/Visor/Board` | Quadro branco e o arquivo .quadro |
| `src/Visor/Recognition` | OCR do Windows e leitura de QR codes |
| `src/Visor/Output` | Miniatura, janela fixada, capturas recentes, área de transferência |
| `src/Visor/Batch` | Converter imagens e juntar em PDF |
| `src/Visor/Preview` | Pré-visualização com Espaço (no Explorer e nas listas do app) |
| `src/Visor/Settings`, `Tray`, `Ui` | Configurações, bandeja e o tema escuro |
| `src/Visor/Infrastructure`, `Hotkeys`, `Native` | Instância única, atalhos globais, início com o Windows, "Abrir com" e as chamadas ao Windows |
| `tests/Visor.Tests` | Testes automáticos (e o gerador das imagens deste README) |
| `tools` | Publicar, gerar o instalador e o ícone |
| `docs/imagens` | As imagens deste README |

O roteiro, a reserva e as fotos das imagens são de exemplo, desenhados pelo próprio gerador.

## Licença

MIT ([LICENSE](LICENSE)): pode usar, copiar e modificar, mantendo o aviso de copyright. O Visor vem como está, sem garantia nem suporte.

Feito com o Claude Code.
