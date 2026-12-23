# Desenvolver o Visor

Precisa do SDK do .NET 10.

- Compilar: `dotnet build Visor.slnx`
- Testes: `dotnet test Visor.slnx` (xUnit; as janelas abrem fora da tela e nada mexe no mouse nem no teclado de quem usa o PC)
- Refazer as imagens e animações do README (as janelas de verdade, desenhadas fora da tela; as animações são gravadas pelo mesmo codificador de GIF do app):

  ```powershell
  $env:VISOR_README_IMAGES = "1"; dotnet test Visor.slnx --filter ReadmeImages
  ```

  No lugar do `1`, os nomes dos arquivos refazem só alguns (`"visor.gif,editor.png"`). Ou no GitHub: Actions → "Imagens do README" (roda sozinho quando o gerador muda e grava as imagens na branch). A `tabela.gif` precisa do OCR em português instalado no Windows; sem ele, fica como estava.

- Instalar a versão compilada no próprio PC: `powershell -ExecutionPolicy Bypass -File tools\publicar.ps1`. Compila, pede para o Visor aberto fechar (nunca mata o processo), instala em `%LOCALAPPDATA%\Programs\Visor` (a mesma pasta do instalador, com o .NET junto), cria os atalhos no Menu Iniciar e no "Enviar para" e abre o app.
- Gerar o instalador (também precisa do Inno Setup 6: `winget install --id JRSoftware.InnoSetup -e --scope user`): `powershell -ExecutionPolicy Bypass -File tools\gerar-instalador.ps1`. Ele sai em `dist\`, fora do git.
- Publicar uma versão: em Actions → "Gerar o instalador" → Run workflow. O GitHub compila o instalador da versão do `Visor.csproj` e cria a versão (tag `v<versão>`) com ele em Releases.
- As configurações ficam em `%LOCALAPPDATA%\Programs\Visor\dados\settings.json` (a janela de Configurações grava ali).
- Decisões, comandos e o histórico de cada fase: [CLAUDE.md](../CLAUDE.md)
- Roteiro de testes à mão: [TESTES-MANUAIS.md](../TESTES-MANUAIS.md)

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
| `tests/Visor.Tests` | Testes automáticos (e o gerador das imagens do README) |
| `tools` | Publicar, gerar o instalador e o ícone |
| `docs` | O guia, esta página e as imagens |

O roteiro, a reserva, a conversa e as fotos das imagens são de exemplo, desenhados pelo próprio gerador.
