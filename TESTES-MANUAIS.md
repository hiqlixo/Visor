# Roteiro de testes do Visor

**Como usar:** faça na ordem que quiser e marque `[x]` no que funcionou. Se algo der errado ou ficar estranho, escreva logo abaixo do item, numa linha começando com `→`: o que você fez e o que apareceu (se tirar um print, cole o caminho). No fim há um espaço para impressões gerais. Quando terminar, me avise que eu leio este arquivo e monto a lista do polimento.

⭐ = você ainda não usou com o mouse; vale começar por eles.

Lembrete: se outro programa já usa o PrtSc, os atalhos do Visor são Ctrl+Shift+1 a 9.

---

## ⭐ Novidades de 02/01: texto, régua e GIF (versão 2.16.0; teste estas primeiro)

- [ ] **Texto** (T): escreva uma frase bem comprida sem apertar Enter: a linha quebra sozinha, e antes da borda da imagem se você começou perto dela. Puxe um lado da caixa para escolher outra largura.
- [ ] No **quadro branco**, o mesmo: digitando e colando um parágrafo (Ctrl+V).
- [ ] **Régua** (G, ou o botão ao lado do ponteiro): clique num canto de um botão, mexa o mouse e clique no outro: aparece a distância em pixels. Com **Shift**, a linha fica reta. Entre os dois cliques, amplie com Ctrl+roda para acertar o pixel. **Esc** desiste.
- [ ] Puxe uma ponta da régua pronta: o número acompanha.
- [ ] **GIF:** grave um GIF, abra no editor, desenhe algo e aperte **Ctrl+C**. Cole no WhatsApp ou no Discord: vai o GIF animado, com o desenho. Repita com **Salvar e fechar**.

## ⭐ Novidades de 23/12: duas correções (versão 2.14.1)

- [ ] **Seleção de área** (Ctrl+Shift+2): passe o mouse por um cartão ou painel e vá até um botão ou campo dentro dele: a marca passa para o botão, e volta para o cartão quando você sai. Em cima de títulos grandes e ícones, ela não deve ficar piscando.
- [ ] Gire a **roda** para marcar a janela inteira e ande pelo cartão, passando por botões: a janela continua marcada.
- [ ] **Copiar tabela** (Ctrl+Shift+4 e **T**) numa tabela com valores curtos ("€ 60", "5"): eles não ficam mais em branco. Se algum ficar, o aviso diz quantas células conferir.

## ⭐ Novidades de 23/12: visual novo (versão 2.14.0)

Só a aparência mudou: tudo deve estar no mesmo lugar e responder às mesmas teclas.

- [ ] **Configurações:** as seções ficam na lateral. Clique em cada uma, mude uma opção e feche: ao reabrir, ela continua como você deixou.
- [ ] **Capturas recentes:** miniaturas até a borda do cartão, com o começo do texto à vista. Diminua a janela: a lateral rola e as Configurações ficam embaixo, separadas por uma linha.
- [ ] **Editor e quadro:** passe o mouse e clique em alguns botões: dá para ver qual ferramenta está escolhida e qual botão está apertado. Só "Salvar e fechar" fica na cor cheia.
- [ ] **Teclado:** nas configurações, ande com Tab: o contorno mostra onde você está. Com o mouse, ele não aparece.
- [ ] **Menu da bandeja, miniatura e painel da gravação:** os textos e os ícones ficam legíveis sobre o fundo novo.

## ⭐ Novidades de 22/12: vídeo com som (versão 2.11.0)

- [ ] Abra um jogo ou um vídeo com som e grave com **Shift+PrtSc**. O painel tem o botão do **alto-falante**, e o MP4 sai com o som, junto com a imagem (repare em falas e tiros).
- [ ] No meio da gravação, clique no **alto-falante**: dali em diante fica sem som; clique de novo e ele volta.
- [ ] **Pausar** e continuar: o trecho parado fica de fora também do som, e a imagem e o som continuam juntos depois.
- [ ] Grave com o som parado no começo (só comece o vídeo depois de uns 5 s): o som entra na hora certa.
- [ ] Ligue ou desligue o **fone** no meio da gravação: o som continua, agora pelo aparelho novo.
- [ ] Configurações → Gravar a tela → **Gravar o microfone**: a sua voz sai junto com o som do computador.
- [ ] Desligue as duas opções: o vídeo sai sem som, e o painel não tem o alto-falante. O GIF nunca tem.

## ⭐ Novidades de 22/12: tabelas e busca (versão 2.10.0)

- [ ] **Ctrl+Shift+4**, aperte **T** (a dica no pé da tela muda para tabela) e selecione uma tabela de um site ou PDF. Cole no **Excel**: cada coluna na sua célula. Cole no Word: sai uma tabela.
- [ ] No editor, **Ctrl+Shift+T** e arraste sobre uma tabela: mesmo resultado. Num texto sem colunas, ele avisa e copia como texto.
- [ ] Nas **capturas recentes**, aperte **Ctrl+F** e digite parte do nome ou da data (`21/12`, `novembro`): aparecem também as antigas, que não estão na lista. Esc limpa a busca; Esc de novo fecha.
- [ ] Ligue **Configurações → Procurar pelo texto das capturas** e procure uma palavra que está escrita numa captura. Na primeira vez ele lê a pasta inteira e mostra quantas faltam; veja se o PC continua leve enquanto isso.
- [ ] Desligue a opção: o arquivo `dados\texto-capturas.json` some.

## ⭐ Novidades de 22/12: o que foi escondido fica escondido (versão 2.9.0)

- [ ] Ao abrir a versão nova pela primeira vez, a bandeja avisa que fechar o editor agora também salva a captura.
- [ ] Numa captura, aperte **P** e arraste sobre um nome: sai uma **tarja preta**. Feche com Esc e arraste a captura pelas **recentes** para o WhatsApp: ela vai com a tarja. Reabra no editor: a tarja ainda se move.
- [ ] Com a tarja selecionada, a barra troca para pixelizar ou desfocar; numa cor da barra, a tarja muda de cor e a próxima seta continua na cor de antes.
- [ ] Esconda algo e aperte **Ctrl+B**: no quadro, arraste a imagem. A tarja vai junto, e não há nada solto por cima dela.
- [ ] Solte **três imagens** do Explorer no editor: ele pergunta se vão para o lote ou se abre só a primeira.
- [ ] Abra duas capturas em duas janelas e passe com **← →** de uma até a outra: a janela que já tem o arquivo vem para a frente.
- [ ] No quadro, escreva com a caneta (D): o traço sai suave como no editor.
- [ ] Abra um GIF grande, desenhe algo e aperte **Ctrl+S**: aparece o andamento, e **Cancelar** deixa o arquivo como estava.

## ⭐ Novidades de 21/12: capturas em pastas por mês e ano (versão 2.7.0)

- [ ] Tire uma captura (Ctrl+Shift+2) e abra a pasta das capturas: ela está dentro de **2026-12**. As antigas continuam soltas na pasta.
- [ ] Clique no ícone da bandeja: as **capturas recentes** mostram as soltas e as da pasta do mês juntas. Tire outra captura com a janela aberta: ela aparece sozinha.
- [ ] **Ctrl+Shift+9** abre a captura mais nova, da pasta do mês. Anote, feche e reabra pelas recentes: as anotações continuam editáveis.
- [ ] Grave um GIF (Ctrl+Shift+PrtSc): o arquivo também vai para a pasta do mês.
- [ ] Configurações → **"Separar em pastas por mês e ano"** desligado: a próxima captura fica solta na pasta, e as recentes continuam mostrando as do mês. Ligue de novo.

## ⭐ Novidades de 15/12: tamanho da letra e ideias do Shottr (versão 2.6.0; teste estas primeiro)

- [ ] No editor, com o texto (**T**), a barrinha do texto tem **Tamanho**: digite **48** e Enter antes de escrever. O texto sai grande. Clique no campo enquanto digita um texto: a caixa continua aberta, e o tamanho muda nela na hora.
- [ ] A setinha ao lado do número abre a lista de tamanhos; **−** e **+** andam por ela. Com o texto selecionado (ou digitando), **Ctrl+Shift+>** aumenta e **Ctrl+Shift+<** diminui, como no Word; com o texto selecionado, as teclas **-** e **+** também.
- [ ] Selecione dois textos de tamanhos diferentes (Shift + clique): o campo fica vazio; escolher um tamanho iguala os dois, e Ctrl+Z desfaz.
- [ ] O mesmo no **quadro branco**: o campo, a lista e as teclas; mudar o estilo (Etiqueta, fonte, negrito) com a caixa aberta não fecha mais o texto.
- [ ] **Imagem por cima de imagem:** cole uma captura sobre outra no editor (Ctrl+V) e, com ela selecionada, escolha **Opacidade** 50% na barra de cima: dá para ver a de baixo. No quadro, a mesma opção aparece com uma imagem selecionada. Feche e reabra a captura pelas recentes: a opacidade continua.
- [ ] No editor, com o mouse sobre uma cor da imagem, **Shift+Tab** copia o código (#RRGGBB); cole no Bloco de Notas. O Tab continua escolhendo a cor para desenhar.
- [ ] Marque um trecho com a seleção (V) e aperte **Ctrl+2**: a vista amplia até o trecho encher a janela (também com anotações selecionadas). Ctrl+0 volta.

## ⭐ Novidades de 07/12: o ponteiro do mouse na captura (versão 2.5.0; teste estas primeiro)

- [ ] Com o ponteiro em cima de um botão, aperte **Ctrl+Shift+2** e selecione uma área em volta dele. Abra a miniatura: no editor aparece o **botão da seta** na barra de baixo. Clique nele (ou **Ctrl+M**): o ponteiro volta no lugar exato em que estava. De novo: some.
- [ ] Com o ponteiro mostrado, arraste-o para outro lugar e puxe um canto para aumentar; esconda e mostre de novo: ele volta como você deixou. Ctrl+Z desfaz.
- [ ] Teste com o ponteiro em forma de **mão** (em cima de um link) e de **barra de texto** (em cima de um campo): a forma certa aparece.
- [ ] Ponteiro **fora** da área selecionada: o botão não aparece, e Ctrl+M só avisa.
- [ ] Configurações → Captura → **"Pôr o ponteiro do mouse nas capturas"** ligado: o print colado no WhatsApp e o arquivo já saem com o ponteiro; no editor ele começa mostrado, e Ctrl+M esconde.
- [ ] Com a opção ligada, feche o editor e reabra a captura pelas **capturas recentes**: o ponteiro continua editável (dá para esconder).
- [ ] Ferramenta do ponteiro (**U**, o botão ao lado da lupa): um clique põe a seta com a ponta no clique; arrastar leva até soltar. Na barra, troque entre **branca, preta, colorida e com anel**; as cores e os 3 tamanhos valem para ela.
- [ ] Com a janela do editor estreita (meia tela), a barra de cima ainda cabe (o Imprimir e o Copiar texto saem da barra quando falta espaço).

## ⭐ Novidades de 02/12: desenhar na tela por um atalho (versão 2.3.0; teste estas primeiro)

- [ ] **Ctrl+Shift+0** liga o modo: o ponteiro vira um ponto vermelho (na primeira vez, aparece o aviso das teclas). Arraste sobre o Chrome, o Explorer e a área de trabalho: o risco aparece.
- [ ] **Ctrl+Shift+0** de novo (ou o **clique direito**) desliga: o desenho fica, e clicar, rolar e digitar nos programas por baixo funciona normal.
- [ ] O Alt voltou ao normal: Alt sozinho abre o menu dos programas, **Alt+Tab** e Alt + clique (VS Code) funcionam.
- [ ] No modo: **Ctrl+Z** desfaz o último risco (segurando, vários); **Esc** apaga tudo; **Esc** de novo, sem nada, sai do modo.
- [ ] No modo: **1 a 6** trocam a cor (o ponto do ponteiro muda de cor) e a **roda do mouse** muda a espessura (o ponto cresce e diminui), com qualquer programa na frente.
- [ ] Fora do modo, Esc, Ctrl+Z e os números voltam para os programas (desfazer no Bloco de Notas, por exemplo).
- [ ] Configurações → **Apagar sozinho (caneta laser)** em 3 s: cada risco some sozinho 3 s depois de pronto, esmaecendo.
- [ ] A cor e a espessura trocadas no modo aparecem nas Configurações depois (ficam gravadas).
- [ ] O traço acompanha o mouse sem atraso no monitor de 360 Hz? Risque rápido e devagar.
- [ ] Faça um print (Ctrl+Shift+2) com o desenho, **com o modo ligado**: o modo desliga, o desenho está na imagem, e o Esc cancela a seleção sem apagar o desenho.
- [ ] Sair do modo pelo clique direito em cima do Explorer ou do Chrome: o menu de contexto deles **não** abre.
- [ ] **Grave um GIF** e risque durante a gravação (com o modo ligado): os riscos aparecem no arquivo, inclusive o que está sendo feito e o da caneta laser sumindo.
- [ ] Compartilhe a tela no Meet ou no Teams e risque: quem assiste vê o desenho.

## ⭐ Novidades de 01/12: gravar a tela em GIF e vídeo (versão 2.1.0; teste estas primeiro)

- [ ] **Ctrl+Shift+PrtSc** (ou bandeja → "Gravar GIF"): selecione uma área (clique numa janela, arraste, ou Enter para a tela). Aparece uma moldura vermelha em volta e o painel embaixo com o tempo e o tamanho. Mexa em alguma coisa (abra um menu, digite, role) e clique em **Parar**: a miniatura mostra o primeiro quadro, e o GIF está na pasta das capturas.
- [ ] **Colar:** depois de parar, Ctrl+V no WhatsApp Web, no Discord ou numa pasta do Explorer: vai o arquivo, e o GIF continua animado.
- [ ] **Shift+PrtSc** (ou "Gravar vídeo (MP4)"): grave uns 20 s de um vídeo do YouTube ou de rolagem rápida. Abra o MP4 pelo clique na miniatura (abre no programa padrão): cores certas, de pé, sem engasgos (o som é da 2.11.0, no começo deste roteiro).
- [ ] **O atalho de novo** durante a gravação para e salva; **Cancelar** não deixa arquivo nenhum.
- [ ] **Pausar:** a moldura e o ponto ficam amarelos; o tempo parado não entra no arquivo.
- [ ] A moldura vermelha e o painel **não** aparecem no arquivo, mesmo com a área na tela inteira. O ponteiro do mouse aparece (Configurações → Gravar a tela → desligar o ponteiro tira).
- [ ] **Menus e dicas:** grave abrindo um menu de clique direito e passando o mouse em botões com dica. Eles aparecem no arquivo? (A gravação copia sem CAPTUREBLT, para o ponteiro não piscar; não sei se no seu Windows os menus entram assim.)
- [ ] Miniatura de uma gravação: arrastar solta o arquivo (GIF ou MP4); "Salvar como" copia o arquivo; não tem o alfinete.
- [ ] Sair pela bandeja no meio de uma gravação: o Visor avisa e continua gravando.
- [ ] Configurações → **Gravar a tela**: quadros por segundo do GIF (10, 15, 20, 30) e do vídeo (15, 30, 60).

## ⭐ Novidades de 27/11: Espaço pré-visualiza (versão 1.7.0; teste estas primeiro)

- [ ] No Explorer, selecione uma foto e aperte **Espaço**: a janela abre no meio do monitor do Explorer, sem tirar o foco dele. **Espaço** de novo fecha; **Esc** também.
- [ ] Com a janela aberta, **↑ ↓ ← →** no Explorer: a janela acompanha a seleção (foto, GIF animado, PDF, .txt, um .zip ou .docx com a miniatura do Windows, uma pasta).
- [ ] **Enter** com a janela em foco (clique nela): imagem abre no Visor, o resto no programa padrão. Duplo clique numa imagem também abre.
- [ ] PDF de várias páginas: os botões ‹ › e, com a janela em foco, PgUp/PgDn trocam a página.
- [ ] **F2** (renomear) e um nome com espaço; digitar com espaço na **busca** e na **barra de endereço**: o Espaço continua normal.
- [ ] Área de trabalho: selecione um ícone e aperte Espaço.
- [ ] Explorer com **várias abas**: a pré-visualização é da aba que está aberta.
- [ ] Configurações → Sistema → **"Espaço pré-visualiza no Explorer"** desligado: o Espaço do Explorer volta ao normal.
- [ ] **Capturas recentes:** mouse sobre uma miniatura + Espaço; ← → passam para a vizinha; fechar as recentes fecha a pré-visualização.
- [ ] **Converter/PDF:** selecione uma linha + Espaço; ↑ ↓ na lista trocam a imagem.
- [ ] Limite conhecido: digitar o nome de um arquivo com espaço no meio para pular até ele na lista ("relatório final") abre a pré-visualização no espaço.

## ⭐ Novidades de 23/11 (versão 1.6.0; teste estas primeiro)

- [ ] **Lupa (1.6.5):** no editor, escolha a lupa (**M**, o ícone de lupa depois do holofote) e arraste sobre um texto pequeno: sai um círculo que mostra ampliado o que está embaixo dele. Mova o círculo: ele amplia o novo ponto. Os três tamanhos da barra mudam o aumento (1,5×, 2× e 3×) e a cor muda a borda. Pelos cantos, a lupa cresce e continua redonda (com Shift, vira elipse).
- [ ] **Imprimir (1.6.5):** o botão da impressora na barra de cima (ou **Ctrl+P**, ou o clique direito → "Imprimir…") abre a janela de impressão do Windows. Escolha "Microsoft Print to PDF": o PDF tem a imagem com as anotações, centralizada; print largo sugere a folha deitada.
- [ ] **Barra mais limpa (1.6.5):** os botões "Fixar na tela" (alfinete) e o de arrastar (três risquinhos) saíram da barra do editor. Fixar continua na miniatura e nas capturas recentes; arrastar para outro app, pela miniatura ou pelas recentes.

- [ ] **Reconhecer áreas:** na seleção de área (Ctrl+Shift+2), pare o mouse sobre um botão do Chrome ou do Explorer: a moldura marca só o botão. Gire a roda para cima: passa para o painel em volta, depois a janela inteira e a tela; para baixo, volta. Clique: a captura é a área marcada. Em cima de uma foto ou vídeo, fica a janela. Em Configurações → "Reconhecer áreas na seleção" desligado, o clique volta a pegar a janela.
- [ ] **Salvar e fechar:** no editor, o botão da direita agora diz "Salvar e fechar": grava, copia a imagem editada (1.6.4: cole no WhatsApp e confira as anotações) e fecha a janela. Ctrl+S continua só gravando. Numa foto do PC fora da pasta das capturas, a pergunta "Substituir?" com Cancelar deixa a janela aberta.
- [ ] **1 = seleção:** no editor, a tecla **1** volta para a seleção (o "mouse"); V também. Os números 2 a 6 continuam nas cores; o vermelho fica no clique (ou tire o 1 da seleção nas configurações e ele volta ao vermelho).
- [ ] **Teclas das ferramentas:** em Configurações → "Teclas do editor", clique na caixa do Retângulo e aperte **Q**. Num editor aberto, Q passa a ser o retângulo. Ponha o **V** no Texto: ele sai da seleção, e a nota diz isso. "Voltar às teclas de fábrica" desfaz. As dicas dos botões mostram as teclas novas nos editores abertos depois.
- [ ] **Caneta (1.6.1):** com a caneta (D), desenhe um risco e logo comece outro em cima dele: sai um risco novo (antes o primeiro se mexia). Escreva uma palavra à mão: o traço sai liso, sem o tremido. Em Configurações → "Suavizar o traço da caneta", compare Desligada e Forte.
- [ ] **Texto, cantos:** selecione um texto e puxe **qualquer um dos quatro cantos**: a letra cresce ou diminui junto, e o canto oposto fica parado.
- [ ] **Texto, mover sem trocar de ferramenta:** com a ferramenta de texto (T), arraste um texto pronto: ele muda de lugar. Um clique sem arrastar abre a edição.
- [ ] **Texto, alças da digitação:** enquanto digita, há uma alça azul em cima (arraste para mover a caixa) e quadradinhos nos lados e nos cantos: pelos lados, a largura muda e as linhas quebram entre as palavras, com a letra do mesmo tamanho; pelos cantos, a letra muda, com o canto oposto parado. Num texto pronto, as alças fazem o mesmo. Soltar volta à digitação, sem confirmar o texto.

## ⭐ Novidades de 19/11, o resto do Shottr 1.10 (versão 1.5.0; teste estas primeiro)

- [ ] **Lupa:** na seleção de área (Ctrl+Shift+2), aperte **L**: a lupa some; L de novo, volta. Feche e abra a seleção: ela lembra a última escolha.
- [ ] **WASD:** na seleção, W A S D andam o cursor 1 px, como as setas (10 px com Shift).
- [ ] **Z segurado:** na seleção, segure **Z**: a tela fica 10× maior em volta do mouse, com a grade dos pixels; mexa o mouse e solte o Z: o cursor fica no pixel que estava sob ele. Arraste uma seleção começando sem zoom e termine segurando Z, encostando a borda num detalhe. Vale também no conta-gotas (Ctrl+Shift+5) e na régua (Ctrl+Shift+6).
- [ ] **Ctrl segurado:** na seleção, solte o Ctrl+Shift do atalho e depois segure só o **Ctrl**: o ponteiro anda devagar (um quarto). Soltar volta ao normal. Confira com dois monitores, passando de um para o outro.
- [ ] **Nome do arquivo:** em Configurações → "Nome do arquivo", escreva `{programa} {data} {hora}`. A linha embaixo mostra como fica. Capture o Chrome com Ctrl+Shift+2: o arquivo começa com "Google Chrome". Com o modelo `teste`, capture duas vezes: a segunda vira "teste (2)". Apague a caixa: volta ao padrão.
- [ ] **Ctrl + clique no editor:** num print com botões, escolha o retângulo (R) e dê **Ctrl + clique** num botão: o retângulo fica em volta dele. Faça o mesmo com o marca-texto (H), o esconder (P), o holofote (S), o recorte (C) e a seleção (V, marca o trecho).
- [ ] **Fora da imagem:** com a seta (A), comece a arrastar no fundo escuro à esquerda da imagem e solte dentro dela: a tela cresce para a esquerda, com a cor da borda do print. Ponha um texto (T) acima da imagem, clicando no fundo escuro. Mova a seta de volta para dentro: a tela diminui. Copie e cole no WhatsApp: vai a tela inteira.
- [ ] **Achatar:** com anotações, **Ctrl+Shift+E** (ou clique direito → "Achatar as anotações"): elas viram parte da imagem e não dá mais para selecionar; **Ctrl+Z** volta a ter as anotações.
- [ ] **Recortar depois de crescer:** com a tela crescida, recorte (C) um pedaço da imagem: a tela volta ao recorte, e o que estava fora fica de fora.

## ⭐ Novidades de 10/11, do Shottr 1.10 (versão 1.4.0)

- [ ] **Tela inteira de um monitor:** com o mouse no monitor da direita, Ctrl+Shift+1. A captura tem só aquele monitor; com o mouse no outro, só o outro. Em Configurações → "Tela inteira com mais de um monitor" → **Todos os monitores**, volta a sair uma imagem com os dois.
- [ ] **Reabrir com as anotações:** capture uma área, ponha uma seta e uma etiqueta com um erro de digitação e feche com Esc. Abra a mesma captura pelas recentes (clique esquerdo na bandeja) ou com Ctrl+Shift+9: a seta e a etiqueta voltam selecionáveis, e aparece o aviso "As 2 anotações da última edição voltaram". Corrija o texto e copie. **Ctrl+Z** logo depois de abrir mostra a captura sem as anotações.
- [ ] **Arrastar depois de reabrir:** numa captura reaberta com anotações, copie (Ctrl+C) e cole no WhatsApp ou no Chrome: chega a imagem **com** as anotações (o arquivo da pasta continua sem elas).
- [ ] **Copiar e salvar:** em Configurações → "Ao fechar o editor de uma captura" → **Copiar e salvar**, anote e feche. O arquivo da pasta fica com as anotações; reabrindo, elas continuam móveis (não "grudadas" na imagem). Volte a opção para **Copiar**.
- [ ] **Arquivo mudado por fora:** abra uma captura reaberta com anotações no Paint, risque algo e salve. Reabrindo no Visor, aparece o arquivo do Paint, sem as anotações antigas por cima.
- [ ] **Desligar:** em Configurações, desligue "Reabrir capturas com as anotações editáveis" e reabra uma captura anotada: volta sem anotações. Ligue de novo.
- [ ] **"Salvar como" com a extensão digitada** (Ctrl+Shift+S no editor): digite `teste.jpg`, depois `teste.jpeg` e `teste.JPG` com o tipo PNG escolhido embaixo. Cada um deve gravar exatamente com o nome digitado, em JPEG, e não `teste.jpg.png`.

## ⭐ Correções da revisão de 08/11 (conferir no Windows; não deu para rodar os testes de tela fora dele)

- [ ] **Sair sem perder edição:** abra uma foto do PC, gire ou anote, e escolha **Sair** na bandeja. Na pergunta, **Cancelar**: o editor continua aberto com a edição (antes fechava e perdia). Com o editor aberto e a pergunta "Salvar as alterações?" na tela, rodar o `tools\publicar.ps1` desiste em 30 s sem mexer em nada.
- [ ] **Lixeira num pendrive:** abra uma imagem de um pendrive (ou cartão) e aperte Delete → "Mover para a Lixeira". O Windows avisa que vai apagar de vez (pendrive não tem Lixeira); "Não" deixa o arquivo.
- [ ] **Moldura numa faixa fina:** capture só a barra de favoritos do Chrome (bem baixa e larga) e aperte F. A moldura aparece, com sombra; Ctrl+C e Ctrl+S funcionam (antes dava "Erro inesperado").
- [ ] **← → durante um diálogo:** numa pasta com fotos grandes ou HEIC, aperte → e logo Ctrl+Shift+S. O "Salvar como" grava a foto que estava na tela quando ele abriu; a seguinte aparece depois.
- [ ] **Imagem que não abre:** numa pasta com um arquivo .jpg quebrado no meio (renomeie um .txt para .jpg), → passa por ele com um aviso e chega na seguinte.
- [ ] **PDF sem localização:** junte em PDF uma foto do celular com GPS: o PDF fica do tamanho da foto (sem o vídeo das "fotos com movimento") e continua nítido. Um TIFF escaneado de várias páginas entra com todas.
- [ ] **Converter PNG transparente para JPEG** (um logo com fundo transparente): o fundo sai branco, não preto.
- [ ] **Botão direito cancela a seleção** (Ctrl+Shift+2 e clique direito sobre a área de trabalho): nenhum menu de contexto aparece por baixo.
- [ ] **Caixa de atalho:** com uma caixa de atalho selecionada, Shift+Tab volta para o campo anterior e Alt+F4 fecha a janela (antes viravam atalhos). Ctrl+Alt+Q mostra o aviso do AltGr.
- [ ] **settings.json à mão:** em Configurações → "Configurações (JSON)", a janela fecha e o Bloco de Notas abre; mude o `thumbnailSeconds`, salve e reabra as Configurações: o tempo novo aparece.
- [ ] **Recentes depois de fixar:** pela lateral das recentes, "Fixar área na tela"; depois clique noutra janela: as recentes não ficam mais por cima de tudo.
- [ ] **Foto do PC copiada:** abra uma foto do PC, gire (Ctrl+R), copie (Ctrl+C) e feche com Esc: pergunta "Salvar as alterações?" (antes fechava e a rotação sumia). Numa captura, copiar e fechar continua sem pergunta.
- [ ] **Fixar a captura com rolagem:** no Chrome com a barra de abas na lateral, faça uma captura com rolagem e fixe pela miniatura: a imagem fixada fica alinhada com a página, não deslocada para a esquerda.
- [ ] **Tela cheia maximizada:** maximize o editor, F11 e F11 de novo: volta maximizado sem cobrir a barra de tarefas.

## ⭐ Novidades de 03/11, ideias do Shottr (teste estas primeiro)

- [ ] **Capturas recentes (como no ShareX):** clique com o botão esquerdo no ícone da bandeja. Abre perto do relógio a janela com as últimas capturas, separadas por dia. Clique numa para abrir no editor; arraste uma para o WhatsApp; clique direito para copiar, fixar na tela ou mandar para a Lixeira. Com a janela aberta, tire uma captura: ela aparece sozinha. O botão direito no ícone continua abrindo o menu.
- [ ] **Instalador (dist\Visor-…-instalador.exe):** num PC sem o Visor (o do seu amigo), instale com os atalhos padrão. O Visor abre no fim, aparece no Menu Iniciar e em Configurações → Aplicativos. Desinstalando por lá, somem o atalho, o "Abrir com" das imagens e o "Enviar para"; as capturas na pasta Imagens ficam.
- [ ] **Ícone por tipo:** em Configurações → Aplicativos → Aplicativos padrão → Visor, escolha o Visor para .png (e os outros que quiser). No Explorer, em Detalhes ou Lista, os .png ganham o ícone azul "PNG"; cada formato tem o seu.
- [ ] **Formato do arquivo:** em Configurações → "Formato do arquivo", escolha JPEG e tire uma captura: o arquivo na pasta sai .jpg e bem menor, e colar (Ctrl+V) continua nítido. Arrastar a miniatura leva o .jpg. Volte para PNG se preferir.
- [ ] **Qualidade do JPEG:** com JPEG escolhido, a linha "Qualidade do JPEG" acende (com PNG fica apagada). Compare uma captura em 70 e outra em 100: a de 100 fica mais nítida e maior.
- [ ] **Cruz da seleção:** Ctrl+Shift+2 sobre uma página branca: a cruz que acompanha o mouse aparece (linha clara com contorno escuro), e também sobre um fundo escuro. O ponteiro (cruz preta fina com contorno branco) fica exatamente em cima das linhas, sem pixel de diferença para nenhum lado; com as setas, os dois andam juntos.
- [ ] **Funções ao lado das recentes:** na janela das capturas recentes, a lateral tem as funções do menu com os atalhos. "Capturar área" tira a janela da frente e ela volta depois da captura (com a captura nova na lista); com o editor depois da captura, ela volta atrás do editor. "Converter ou juntar em PDF…" abre a janela e as recentes ficam.
- [ ] **Limpar as recentes:** o botão **Limpar** tem "Limpar a lista" (os arquivos continuam na pasta e só as capturas novas aparecem; "Mostrar todas de novo" desfaz) e "Mover as capturas da lista para a Lixeira…" (pergunta antes).

- [ ] **Fechar copiando:** anote uma captura e feche com Esc (ou o X). Não pergunta mais nada: a imagem anotada já está copiada (cole com Ctrl+V no WhatsApp). Em Configurações → "Ao fechar o editor de uma captura" dá para trocar por "Copiar e salvar" ou "Perguntar". Fotos abertas do PC continuam perguntando.
- [ ] **Copiar um trecho:** no editor, aperte V e arraste num lugar vazio da imagem. O trecho fica marcado: Ctrl+C copia só ele, Enter recorta nele, Ctrl+Shift+C lê o texto dele e Esc desmarca. Com zoom, segure Shift ao arrastar.
- [ ] **Miniatura:** em Configurações, o tempo da miniatura tem "Até usar" (ela só sai quando você arrasta, abre ou fecha). Com o mouse em cima dela, o botão novo "Salvar como…" grava uma cópia onde você quiser, em PNG ou JPEG.
- [ ] **OCR juntando linhas:** copie (Ctrl+Shift+4) um parágrafo de PDF ou de slide e cole no Word ou no Bloco de Notas. Deve sair corrido, sem quebra no meio da frase, e palavras partidas com hífen voltam inteiras. Listas continuam uma por linha. Dá para desligar em Configurações.
- [ ] **Atalhos novos:** Ctrl+Shift+8 abre a imagem copiada no editor; Ctrl+Shift+9 abre a última captura. Dá para trocar em Configurações.
- [ ] **OCR em inglês:** copie (Ctrl+Shift+4) um parágrafo de artigo em inglês. Deve sair com as palavras certas (antes "Hello" virava "Helio"). Se um trecho curto sair trocado, escolha o idioma em Configurações → "Idioma do texto (OCR)".
- [ ] **Editor em meia tela:** encaixe o editor numa metade da tela (Windows + ←). A barra cabe inteira; "Copiar" e "Salvar" ficam só com o ícone.
- [ ] **Caneta (D):** desenhe à mão livre; um clique faz um ponto.
- [ ] **Formas cheias:** com o retângulo ou a elipse, a barra mostra três opções: só contorno, cheio e translúcido. Vale também para a forma selecionada.
- [ ] **Seta:** a barra mostra uma ponta, duas pontas ou linha. A linha saiu da lista de ferramentas, mas o L continua funcionando.
- [ ] **Esconder (P):** a barra escolhe entre tarja, pixelizar e desfocar; nos dois últimos, o "Aa" esconde só as letras e deixa o fundo nítido.
- [ ] **Copiar e duplicar anotações:** com uma anotação selecionada, Ctrl+C e depois Ctrl+V cola uma cópia ao lado. Ctrl+D duplica; Alt + arrastar leva uma cópia e deixa a original.
- [ ] **Cor própria:** Tab pega a cor da imagem que está sob o mouse, e ela vai para a 7ª bolinha. Clique na 7ª bolinha para ver mais cores, digitar um código #RRGGBB ou pegar a cor da imagem.
- [ ] **Contador (N):** a barra tem − e + para escolher o número (do próximo contador, ou do selecionado).
- [ ] **Holofote (S):** os três tamanhos da barra mudam o quanto o resto da imagem escurece.

---

## 0. ⭐ Novidades do polimento (02/11)

- [ ] Bandeja: o menu está escuro, com ícones; **Configurações…** abre a janela nova. Mude o tempo da miniatura e confira na próxima captura; clique numa caixa de atalho e aperte uma combinação nova.
- [ ] **Rolagem (Ctrl+Shift+7) no Chrome:** passe o mouse sobre a página. Só a página deve ficar destacada, sem as abas. Clique, use **Rolar sozinho** e espere: ele para e conclui sozinho no fim. A imagem sai sem a barra de abas e sem a barra de rolagem, mesmo com vídeo tocando na página.
- [ ] Editor, **seta:** desenhe e, sem trocar de ferramenta, puxe as pontas; puxe a **bolinha azul do meio** para entortar. Troque a cor (1–6) e a espessura (- e +) com ela selecionada.
- [ ] Editor, **retângulo/elipse:** puxe os cantos e os lados; arraste pelo traço para mover.
- [ ] Editor, **texto (T):** a barrinha no alto troca o estilo (contorno, etiqueta, sombra, simples), a fonte e o negrito; puxe o canto do texto para aumentar.
- [ ] Editor, **moldura:** o botão abre o painel. Experimente "Da imagem", sombra forte, cantos redondos e a proporção 16:9.
- [ ] Editor, **OCR (Ctrl+Shift+C):** arraste sobre um trecho; só ele é copiado.
- [ ] **Ajustes (Ctrl+E) num print:** o brilho para baixo escurece o fundo branco; segure "Comparar" para ver a original.
- [ ] Perguntas do editor (salvar, substituir, Lixeira) agora são escuras, com botões que dizem a ação.
- [ ] O app agora se chama **Visor**: o ícone novo e o nome aparecem na bandeja, na barra de tarefas, no Menu Iniciar e no "Abrir com" (o atalho antigo "Captura" some).

---

## 1. Bandeja e início

- [ ] Clique direito no ícone da bandeja abre o menu; o esquerdo abre as capturas recentes.
- [ ] Em Configurações, "Iniciar com o Windows" está ligado; depois de reiniciar o PC, o Visor aparece sozinho na bandeja.
- [ ] "Pasta das capturas" abre a pasta com os prints.
- [ ] Em Configurações → "Arquivos do app", o botão **Log** abre o registro no Bloco de Notas (só para ver que abre).

## 2. Capturar a tela

- [ ] **Ctrl+Shift+1:** tela inteira. Aparece a miniatura no canto e a imagem já está copiada (cole no WhatsApp ou no Paint).
- [ ] **Ctrl+Shift+2:** a tela congela; arraste uma área. Sai só a área, copiada.
- [ ] Na seleção, passe o mouse sobre uma janela: ela fica destacada. **Um clique sem arrastar** captura a janela inteira.
- [ ] A lupa acompanha o cursor; as **setas** movem o cursor 1 pixel (Shift+setas, 10).
- [ ] **Shift** segurado enquanto arrasta: a seleção fica quadrada.
- [ ] **Espaço** segurado enquanto arrasta: move a seleção inteira em vez de mudar o tamanho.
- [ ] **Enter** captura o monitor inteiro; **Esc** cancela sem capturar nada.
- [ ] **C** durante a seleção copia a cor que está sob o cursor (#RRGGBB).
- [ ] **Ctrl+Shift+3:** repete exatamente a última área, sem selecionar de novo.
- [ ] Bandeja → "Área em 3 s" e "Tela inteira em 3 s": aparece a contagem e a captura sai depois (dá tempo de abrir um menu de outro programa).
- [ ] Dentro de um jogo em tela cheia, Ctrl+Shift+2 tira a tela inteira em silêncio (só um som), sem travar nem minimizar o jogo.

## 3. Miniatura depois da captura

- [ ] Some sozinha depois de uns 6 segundos; com o mouse em cima, espera.
- [ ] Clicar nela abre o editor.
- [ ] Arrastar a miniatura para o WhatsApp, o Chrome ou uma pasta solta a imagem lá.
- [ ] Os botões dela funcionam: fixar na tela (no lugar onde estava), mostrar na pasta, fechar.

## 4. Utilitários

- [ ] **Ctrl+Shift+4 (OCR):** selecione um texto na tela; o texto vai copiado. Cole no Bloco de Notas e confira os acentos.
- [ ] Ctrl+Shift+4 sobre um QR code: copia o conteúdo (o link).
- [ ] **Ctrl+Shift+5 (conta-gotas):** clicar copia a cor (#RRGGBB).
- [ ] **Ctrl+Shift+6 (régua):** passar o mouse mostra a medida até a cor mudar; clicar copia "largura × altura"; arrastar mede um retângulo.
- [ ] **Imagem fixada na tela** (pela miniatura): arrastar move; roda do mouse muda o tamanho; Ctrl+roda deixa transparente; Ctrl+C copia; 0 volta ao normal; Esc ou duplo clique fecha.

## 5. ⭐ Captura com rolagem

- [ ] **Ctrl+Shift+7** numa página longa do Chrome: selecione a área da página, role devagar com a roda e aperte Enter. A imagem longa não tem pedaços repetidos nem faltando.
- [ ] O mesmo com o botão **"Rolar sozinho"**: para no fim da página, ou quando você mexe o mouse.
- [ ] Site com barra fixa no topo: a barra aparece só uma vez, lá em cima.
- [ ] Uma conversa longa do WhatsApp Web, ou um PDF aberto no navegador.
- [ ] **Esc** cancela no meio.

## 6. Editor (anotar prints)

- [ ] Ferramentas pelas letras: **A** seta, **L** linha, **R** retângulo, **E** elipse, **T** texto, **H** marca-texto, **P** esconder, **C** recortar, **N** contador (1, 2, 3…), **S** holofote, **B** borracha, **V** selecionar.
- [ ] Cores pelas teclas **2 a 6** (o 1 é a seleção); espessura com **-** e **+**.
- [ ] Com **V**, selecionar uma anotação: mover, trocar a cor, **Delete** apaga.
- [ ] **Ctrl+Z / Ctrl+Y** desfazem e refazem tudo, inclusive recorte e moldura.
- [ ] Texto: digitar com acentos; clicar fora termina.
- [ ] **Borracha (B)** sobre um texto num fundo liso: o texto some sem deixar mancha.
- [ ] **Moldura (F ou botão):** os fundos do painel (degradês, cores lisas e "Da imagem"); Ctrl+Z tira.
- [ ] **Ctrl+Shift+C** copia o texto da imagem.
- [ ] Copiar (**Ctrl+C**), Salvar (**Ctrl+S**), Salvar como PNG ou JPG (**Ctrl+Shift+S**) e Imprimir (**Ctrl+P** ou o botão da impressora; escolha "Microsoft Print to PDF" para testar sem papel).
- [ ] Zoom: Ctrl+roda, **Ctrl+0** ajusta à janela, **Ctrl+1** 100%, clique no número do zoom.
- [ ] Fechar uma foto do PC com alterações não salvas pergunta antes; **Cancelar** deixa a janela aberta, também ao escolher **Sair** na bandeja (uma captura copia a imagem editada sem perguntar).

## 7. ⭐ Visualizador de imagens

- [ ] No Explorer, clique direito numa foto → **Abrir com** → o Visor está na lista e abre rápido.
- [ ] (Opcional) Configurações → Aplicativos → Aplicativos padrão: o Visor aparece como opção para fotos.
- [ ] **← →** (também PgUp/PgDn, Home/End e os botões laterais do mouse) passam pelas fotos da pasta, na ordem do Explorer, sem demora.
- [ ] Abre **HEIC** (foto do iPhone), **WebP**, **AVIF**, GIF e PNG transparente (aparece o xadrez atrás).
- [ ] Foto tirada em pé no celular abre em pé.
- [ ] **Ctrl+R / Ctrl+Shift+R** giram; os botões da barra espelham e redimensionam.
- [ ] Arrastar uma imagem do Explorer para dentro da janela abre essa imagem.
- [ ] **Ctrl+V** com uma imagem copiada: ela entra por cima, como uma camada que dá para mover.
- [ ] **F11** tela cheia (Esc sai); com zoom, o botão do meio ou **Espaço+arrastar** movem a imagem.
- [ ] **Delete** pergunta, manda para a Lixeira e mostra a próxima.
- [ ] Salvar por cima de uma foto do PC pergunta antes de substituir.
- [ ] Num HEIC ou WebP, **Ctrl+S** vai para "Salvar como" (o Windows não grava esses formatos).

## 8. ⭐ Lote 1 (girar sem perda, GIF, recorte)

- [ ] Gire um JPEG do celular e salve: aparece "Salva sem perder qualidade"; no visualizador do Windows a foto também aparece girada.
- [ ] Um GIF animado toca; ao desenhar algo nele, a animação para e aparece um aviso.
- [ ] Recorte (**C**): proporções Livre, 1:1, 4:3, 3:2 e 16:9; arrastar mais alto que largo vira em pé; o tamanho aparece durante o arrasto.
- [ ] **"Aparar bordas"** num print com faixa branca em volta.
- [ ] **Mostrar no Explorer** e **Copiar caminho** (na barra de baixo e no clique direito).

## 9. ⭐ Lote 2 (ajustes e informações)

- [ ] **Ctrl+E:** mexer nas barras muda a imagem na hora; **Aplicar** grava; Ctrl+Z desfaz; **Cancelar** volta como estava.
- [ ] **Automático** numa foto escura ou apagada.
- [ ] **Documento** numa foto de papel com sombra: fica branco, com o texto escuro e legível.
- [ ] Duplo clique numa barra volta para o zero; **Redefinir** zera tudo.
- [ ] **I** abre o painel: data, câmera, exposição e local de uma foto do celular.
- [ ] **Remover localização** numa *cópia* de uma foto com GPS: o local some do painel, e a foto continua igual.

## 10. ⭐ Lote 3 (converter e juntar em PDF)

- [ ] No Explorer, selecione 3 a 5 fotos → clique direito → **Mostrar mais opções → Enviar para → Visor (converter ou PDF)**: a janela abre com essas fotos.
- [ ] Bandeja → **"Converter ou juntar em PDF…"** abre a janela vazia; arraste fotos e uma pasta para dentro.
- [ ] Clique direito no visualizador → "Converter ou juntar em PDF…": vem a pasta inteira, com a foto aberta selecionada.
- [ ] As miniaturas aparecem em pé; ▲ ▼, Alt+↑↓, Delete, **Nome**, **Data** e **Limpar** funcionam.
- [ ] Converter HEIC → JPEG reduzido a **1920**: cria a pasta **Convertidas**; "Abrir pasta" funciona; as fotos estão em pé e com a data certa (abra uma no Visor e aperte I).
- [ ] Converter de novo: as cópias ganham "(2)" e nada é substituído.
- [ ] **"Mudar…"** a pasta de saída.
- [ ] **Juntar em PDF** (A4, com margem): "Abrir PDF" abre; as páginas estão na ordem da lista; fotos largas ficam com a folha deitada.
- [ ] PDF com **Documento** a partir de fotos de papel (receita, exame): fundo branco e texto legível.
- [ ] Mandar esse PDF pelo WhatsApp e abrir no celular.
- [ ] **"Parar"** no meio de um lote grande (umas 50 fotos).

---

## 11. ⭐ Quadro branco

- [ ] Bandeja → **"Quadro branco"** abre o quadro claro com pontos; a lateral das capturas recentes também tem o item.
- [ ] Caneta (D), marca-texto (M), seta (A), linha (L), retângulo (R), elipse (E/O), texto (T) e nota (N) desenham; Shift faz quadrado, círculo e 45°.
- [ ] Um clique com a nota faz uma nota amarela e já abre para escrever; texto longo diminui a letra para caber.
- [ ] Faça uma captura e aperte **Ctrl+V** no quadro: a imagem entra no meio. Arraste a miniatura de uma captura para o quadro.
- [ ] Roda rola, Ctrl+roda dá zoom no mouse, Espaço + arrastar e o botão do meio movem; Ctrl+0 mostra tudo; o "100%" do canto volta ao tamanho real.
- [ ] Selecionar por área, mover, mudar o tamanho pelas alças, mudar a cor e a espessura dos selecionados, Delete, Ctrl+Z / Ctrl+Y.
- [ ] Borracha (B) apaga o que passar por cima.
- [ ] Feche e abra de novo: o quadro volta igual, na mesma posição. **☰ → Novo quadro** começa outro; **Abrir quadro…** volta ao anterior (pasta Quadros).
- [ ] **Copiar** e cole no WhatsApp ou no Paint; **Exportar** grava um PNG.

## 12. Sem internet

- [ ] No Monitor de Recursos (resmon → Rede), o **Visor.exe** não aparece, nem depois de um dia aberto.
- [ ] Configurações → Sistema não tem mais nada sobre versão nova; o menu da bandeja também não.

## Impressões gerais

Coisas lentas, feias, confusas, que você esperava que funcionassem de outro jeito ou que sentiu falta:

- 
