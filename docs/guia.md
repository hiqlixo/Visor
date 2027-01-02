# Guia do Visor

Tudo o que o Visor faz, função por função. Para começar, os [atalhos principais](../README.md#atalhos) bastam. As teclas de cada ferramenta aparecem nas dicas dos botões.

- [Capturar](#capturar)
- [Depois de capturar](#depois-de-capturar)
- [Editor](#editor)
- [Quadro branco](#quadro-branco)
- [Visualizador](#visualizador)
- [Bandeja e configurações](#bandeja-e-configurações)

## Capturar

![Seleção de área sobre a tela congelada, com o tamanho e a lupa](imagens/selecao.png)

- Área (Ctrl+Shift+2, ou PrtSc se estiver livre), sobre a tela congelada, com lupa (L esconde) e tamanho em pixels. A seleção reconhece as caixas em volta do mouse (um botão, um campo, um cartão): um clique pega a área marcada, e a roda do mouse passa para as maiores, a janela inteira e a tela. Para acertar a borda: setas ou WASD andam 1 px, Z segurado amplia a tela 10× e Ctrl segurado deixa o ponteiro 4× mais lento.
- Tela inteira (Ctrl+Shift+1) do monitor onde está o mouse (ou de todos juntos, nas configurações), repetir a última área (Ctrl+Shift+3), a janela da frente e com atraso.
- Captura com rolagem (Ctrl+Shift+7): você rola ou ela rola sozinha, e costura a página inteira.
- Gravar a tela em GIF (Ctrl+Shift+PrtSc) ou em vídeo MP4 (Shift+PrtSc): seleciona a área, grava com o ponteiro do mouse, pausa e para pelo painel (ou o atalho de novo). O arquivo vai para a pasta das capturas (na do mês) e para a área de transferência, pronto para colar num chat. O vídeo leva o som do computador (jogo, vídeo, chamada) e, se você ligar nas configurações, o microfone; o botão do alto-falante no painel tira e devolve o som. O GIF não tem som. O GIF é feito pelo próprio Visor e o MP4 pelo codificador do Windows, sem ffmpeg.
- Desenhar na tela ao vivo (Ctrl+Shift+0 liga e desliga o modo): arraste para riscar por cima de qualquer programa, e o risco fica enquanto você usa o PC. No modo, Esc apaga tudo, Ctrl+Z desfaz, 1 a 6 trocam a cor, a roda do mouse, a espessura, e Shift deixa o risco reto; nas configurações, o risco pode sumir sozinho, como uma caneta laser. Aparece nos prints, nas gravações e no compartilhamento de tela.
- Texto da tela por OCR, em português e inglês, e QR codes (Ctrl+Shift+4). Com **T** na seleção, copia uma **tabela** com as colunas separadas, para colar no Excel ou no Word (no editor, Ctrl+Shift+T). Se alguma célula não puder ser lida, ela fica vazia e o aviso diz quantas são; o OCR também pode trocar um número, então confira antes de usar.
- Conta-gotas (Ctrl+Shift+5), régua (Ctrl+Shift+6) e fixar uma área na tela.
- Com jogo em tela cheia, captura a tela inteira em silêncio.

## Depois de capturar

![Capturas recentes, separadas por dia, com as funções do menu ao lado](imagens/recentes.png)

- Miniatura no canto: arraste para o WhatsApp ou o Chrome, clique para abrir no editor, fixe na tela ou salve onde quiser.
- **Capturas recentes:** clique esquerdo no ícone da bandeja (o direito abre o menu). Os GIFs e vídeos gravados aparecem junto, com um selo e a duração. Clique abre no editor, arrastar solta em outro app, e o botão Limpar esvazia a lista sem apagar nada. Ao lado ficam as funções do menu, como no ShareX: escolher uma captura tira a janela da frente, e ela volta quando a captura termina. A busca (Ctrl+F) olha a pasta inteira, pelo nome e pela data; com **Procurar pelo texto das capturas** ligado nas configurações, acha também o que está escrito nas imagens. O texto é lido e guardado só no seu PC, e desligar apaga.
- Ctrl+Shift+8 abre a imagem copiada no editor; Ctrl+Shift+9, a última captura.

## Editor

![O editor com um print anotado](imagens/editor.png)

- Seta (reta, curva ou de duas pontas), linha, retângulo e elipse (contorno, cheio ou translúcido), caneta (com Shift, o traço sai reto), texto com estilos e fontes, marca-texto, contador, holofote e lupa (um círculo que amplia o que está embaixo, 1,5× a 3×).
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
- O texto quebra a linha sozinho quando fica comprido ou chega na borda da imagem (no quadro branco, quando fica comprido); puxar um lado da caixa escolhe outra largura.
- Régua (G): clique em dois pontos e a distância em pixels aparece na imagem; na diagonal, também a largura e a altura. Shift deixa a linha reta, arrastar também mede, e as pontas se ajustam depois.
- Teclas das ferramentas nas configurações (de fábrica, as letras do Shottr e o 1 na seleção). "Salvar e fechar" grava, copia a imagem editada e fecha; Ctrl+S só grava.
- Fechar o editor de uma captura copia a imagem editada e salva no arquivo dela (dá para trocar nas configurações).
- Reabrir uma captura (pelas recentes ou Ctrl+Shift+9) traz as anotações de volta, ainda editáveis: dá para corrigir um erro de digitação numa etiqueta sem refazer o print. Ficam guardadas as 30 capturas editadas mais recentes.

**Trecho e texto:** com a seleção (V), arraste sobre uma parte da imagem. Ctrl+C copia só ela, Enter recorta e Ctrl+Shift+C lê o texto dela, com as linhas quebradas no meio da frase já juntas.

**Moldura:** fundo em degradê (ou a própria imagem desfocada), cantos arredondados, sombra e proporção, para mandar ou pôr numa aula.

![Um recorte da tabela com moldura em degradê](imagens/moldura.png)

## Quadro branco

Um quadro sem bordas para organizar ideias em volta das capturas, no espírito do tldraw (bandeja → "Quadro branco" ou `Visor.exe board`).

![O quadro branco com capturas, notas adesivas, seta, texto e caneta](imagens/quadro.png)

- Caneta e marca-texto (retos com Shift), borracha, seta (com uma, duas ou nenhuma ponta), retângulo, elipse (contorno, translúcido ou cheio), texto com os mesmos estilos do editor e nota adesiva, nas cores e espessuras da barra. As teclas são as mesmas do editor.
- Cole uma captura com Ctrl+V ou arraste imagens (e a miniatura da captura) para dentro; clique direito numa imagem abre ela no editor.
- Roda rola, Shift+roda vai para o lado, Ctrl+roda dá zoom; Espaço + arrastar, o botão do meio ou a mão (H) movem o quadro. Ctrl+0 mostra tudo.
- Seleção por área, Shift+clique, Alt + arrastar duplica, alças para mudar o tamanho, ] e [ trazem para a frente e mandam para trás, desfazer sem limite.
- Grava sozinho num arquivo .quadro (na pasta Quadros, dentro da pasta das capturas), com as imagens dentro dele. "Novo quadro" começa outro sem perder o anterior; "Copiar" e "Exportar" tiram uma imagem PNG do quadro ou da seleção.

## Visualizador

![Uma foto aberta no visualizador, com o painel de informações](imagens/visualizador.png)

- Abre qualquer imagem do PC (PNG, JPEG, GIF animado, WebP, HEIC, AVIF, JPEG XL) e percorre a pasta com ← e →.
- GIF animado continua tocando enquanto você edita: a barra de quadros embaixo apaga, duplica, inverte e muda o tempo de cada quadro, e cada anotação pode aparecer em todos os quadros ou só em alguns. Salvar como .gif grava todos, e Ctrl+C copia o GIF inteiro, já editado, para colar numa conversa ou numa pasta (o clique direito copia só o quadro mostrado, como imagem).
- Gira JPEG sem perder qualidade; ajustes (automático, brilho, contraste, modo Documento); informações da foto e remover a localização.
- Cada formato tem o próprio ícone, que o Windows mostra nos arquivos dos tipos em que o Visor é o app padrão (Configurações → Aplicativos → Aplicativos padrão → Visor):

![Os ícones de PNG, JPG, GIF, WebP, HEIC, HEIF, AVIF, JPEG XL, BMP, TIFF e ICO](imagens/icones.png)

- **Espaço pré-visualiza**, como o Quick Look do Mac: com um arquivo selecionado no Explorer ou na área de trabalho, Espaço mostra a imagem (GIF animado também), o vídeo (toca ali mesmo), o PDF ou o texto sem abrir nenhum programa, e as setas passam para o próximo; Espaço ou Esc fecha, Enter abre. Outros arquivos mostram a miniatura do Windows, o tipo e o tamanho. Vale também nas capturas recentes (a que está sob o mouse) e no converter/PDF. No Explorer vem desligado: ligue em Configurações → Sistema.
- Converte várias imagens de uma vez e junta em PDF (também pelo "Enviar para" do Explorer):

![Converter ou juntar várias imagens em PDF](imagens/lote.png)

## Bandeja e configurações

<table>
  <tr>
    <td valign="top"><img src="imagens/bandeja.png" alt="Menu da bandeja com os atalhos" width="300"></td>
    <td valign="top"><img src="imagens/configuracoes.png" alt="Janela de configurações" width="480"></td>
  </tr>
</table>

Tudo muda na hora, sem botão de salvar: o que acontece depois de cada captura, a pasta (com uma subpasta por mês, como `2026-12`, que dá para desligar), o nome do arquivo (com a data, a hora e o programa que estava na frente) e o formato (PNG, o padrão, ou JPEG, bem menor, com a qualidade escolhida), pôr o ponteiro do mouse nas capturas, os atalhos (gravados apertando a combinação) e as teclas das ferramentas do editor, o que fechar o editor faz, a suavização da caneta, o idioma do OCR, a busca pelo texto das capturas, os quadros por segundo e o som das gravações, a cor, a espessura e a caneta laser do desenho na tela, o Espaço no Explorer e iniciar com o Windows.
