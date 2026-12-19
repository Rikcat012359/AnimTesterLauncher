# Anim-Tester Launcher

Launcher para Windows que inicia o executável original do SM64CoopDX e baixa os scripts do Anim-Tester e Speedometer diretamente do GitHub para a pasta de mods do usuário.

## Incluído

- Launcher Windows Forms em .NET 8.
- Seleção da pasta do jogo que contém `sm64coopdx.exe`.
- Detecção/validação da pasta de dados usada pelo SM64CoopDX em `%AppData%`.
- Salvamento das configurações em `%LocalAppData%\AnimTesterLauncher\settings.json`.
- Inicialização do executável original, sem modificá-lo.
- Download do Anim-Tester e do Speedometer diretamente de revisões imutáveis do GitHub.
- Verificação dos Git blob IDs e de marcadores esperados antes de instalar os scripts.
- Instalação em pastas independentes (`mods/anim-tester` e `mods/speedometer`), preservando os demais mods.
- Gate de sincronização: comando, controles e HUD do Anim-Tester ficam indisponíveis até o jogador local estar conectado e a área atual estar sincronizada.
- Votação de autorização no chat público: 75% de aprovação, prazo de 30 segundos, um voto por jogador e expiração quando a composição da sala muda.
- Monitoramento do processo `sm64coopdx.exe` e botão para focar a janela do jogo.
- Ativação automática dos mods instalados usando a opção oficial `--enable-mod` do próprio SM64CoopDX; não depende de `/luaf` nem cria mod-reserva.
- Simulador local de 100% de aprovação para testar a interface do Launcher, sem enviar votos.
- Comando de teste solo `/anim-test-simulate-approval`, bloqueado quando há mais de um jogador conectado.
- Speedometer independente: lê `gMarioStates[0].forwardVel` e desenha apenas o HUD; não altera ações, velocidades ou física do Mario.
- Build self-contained Windows x64 pelo GitHub Actions.

## Como executar

1. Baixe o ZIP `AnimTesterLauncher-win-x64` em **Actions → Build Windows Launcher → Artifacts**.
2. Extraia o ZIP para uma pasta.
3. Abra `AnimTesterLauncher.exe`.
4. Selecione a pasta onde está `sm64coopdx.exe`.
5. Confirme a pasta AppData que o jogo realmente utiliza.
6. Clique em **Atualizar mods + iniciar jogo**. O Launcher baixa e verifica os dois scripts do GitHub; depois abre o jogo. Mesmo que o download falhe, ele inicia o SM64CoopDX e preserva as versões locais anteriores.
7. O botão **Iniciar SM64CoopDX** inicia o jogo imediatamente, sem depender de conexão com a internet. Para carregar atualizações recém-instaladas, reinicie o jogo.
8. O Launcher inicia o jogo com `--enable-mod anim-tester` e ativa também Speedometer e Memory Bridge quando estiverem instalados. Não é necessário habilitar os mods manualmente em **Mods & Gamemodes**. Entre em uma partida, aguarde a sincronização e use `/anim-test`.
9. Use `/anim-test` ou `Z + D-pad Down` para iniciar a solicitação de autorização.
10. O mod mostra uma linha pronta. Envie essa linha manualmente no chat público; os demais jogadores respondem com `!ANIMYES código` ou `!ANIMNO código`.
11. O teste só é liberado quando pelo menos 75% dos jogadores conectados aprovam. Depois da aprovação, use `/anim-test` novamente para abrir o menu.
12. Para teste sem outros participantes, o Launcher pode copiar `/anim-test-simulate-approval`. Cole o comando no chat apenas em uma sala sincronizada com exatamente um jogador conectado. O comando é recusado em salas com mais jogadores.

O painel de simulação do Launcher testa apenas o cálculo visual de aprovação no próprio EXE; ele não altera a autorização no jogo e não envia votos. O comando de teste solo no Lua só funciona quando há exatamente um jogador conectado. Em multiplayer, todos os votos continuam sendo reais.

A votação funciona com jogadores que usam o SM64CoopDX normal: eles não precisam instalar o Anim-Tester nem um EXE editado, pois votam com mensagens comuns do chat. O jogo não oferece uma API Lua para o launcher injetar mensagens globais automaticamente; por isso, o solicitante precisa publicar a linha exibida pelo mod. Consulte [docs/anim-tester-approval-vote.md](docs/anim-tester-approval-vote.md) para as regras completas.
## Speedometer independente

O Speedometer aparece como um mod separado em **Mods & Gamemodes**. Habilite-o uma vez; depois, o HUD é desenhado automaticamente em qualquer partida sempre que o estado do Mario local estiver disponível. Seu checkbox **Enable Speedometer** controla apenas a exibição local. O script lê `gMarioStates[0].forwardVel` e desenha o valor no HUD; não registra hooks de ação, não chama `set_mario_action` e não modifica velocidade, posição ou física do Mario. O arquivo fica em [`mods/speedometer/main.lua`](mods/speedometer/main.lua).

## Controles do Anim-Tester

- D-pad esquerda/direita: mudar animação ou quadro.
- D-pad cima/baixo: mudar animação em passos maiores.
- A: reiniciar animação.
- B: pausar/retomar a reprodução.
- Z: alterar altura de exibição.
- L/Y: alterar estado das mãos.
- R/X: alterar estado dos olhos.
- Analógico esquerdo: girar o modelo.
- Start: sair do teste.

## Pastas de dados

No Windows, SM64CoopDX resolve a pasta de usuário automaticamente. O launcher valida a pasta selecionada para evitar instalar o mod em um diretório que o jogo não lê. A pasta comum é `%AppData%\sm64coopdx`; instalações mais antigas podem usar `%AppData%\sm64ex-coop`.

## Compilar manualmente

Instale o [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) e execute na raiz do repositório:

```powershell
dotnet publish .\src\AnimTesterLauncher\AnimTesterLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

O executável publicado ficará em:

```
src/AnimTesterLauncher/bin/Release/net8.0-windows/win-x64/publish/
```

## Build no GitHub

O workflow executa em cada push para `main`, Pull Request ou acionamento manual. Para baixar o pacote, abra **Actions**, selecione a última execução bem-sucedida e baixe o artefato `AnimTesterLauncher-win-x64`.

Ao criar uma tag `v*`, o workflow também publica um Release com o ZIP do launcher.

## Carregamento remoto do GitHub

O Launcher busca os scripts de URLs `raw.githubusercontent.com` presas a commits específicos. Antes de gravar qualquer arquivo, calcula o Git blob ID (identificador SHA-1 do objeto Git) e compara com o ID esperado, além de verificar metadados e funções essenciais. Os scripts são baixados e verificados antes de substituir os arquivos locais. O Anim-Tester e o Speedometer continuam sendo mods normais, carregados pela pasta `mods/` do próprio jogo. O botão **Rodar Anim-Tester** inicia `sm64coopdx.exe` com `--enable-mod anim-tester` (e ativa Speedometer/Memory Bridge quando estiverem instalados). Isso usa o carregador oficial do jogo, não cria uma pasta de mod-reserva e não depende de `/luaf`. Como o SM64CoopDX carrega mods durante a inicialização, uma sessão já aberta precisa ser fechada e reiniciada pelo Launcher. As revisões remotas dos mods incluídos só mudam quando o Launcher é atualizado com novos commits e IDs aprovados.

## Integração e limites técnicos

O Launcher não usa `/lua` nem `/luaf` para carregar o Anim-Tester. Esses comandos não estão disponíveis nos executáveis Release comuns. Em vez disso, ele passa a opção oficial `--enable-mod` para o próprio SM64CoopDX, usando os nomes relativos reais dos diretórios (`anim-tester`, `speedometer` e `coopdx-memory-bridge`). O jogo continua carregando cada script pelo seu sistema normal de mods, com o contexto isolado e as APIs esperadas pelo mod.

A opção `--enable-mod` só é aplicada na inicialização. Portanto, não é possível carregar um mod novo numa sessão que já está aberta: é preciso fechar e iniciar o jogo pelo Launcher. O código dos mods não é enviado automaticamente a outros jogadores. O Launcher não injeta DLL, não altera a memória do processo, não falsifica votos nem ignora regras do servidor. Use apenas código conhecido e obtenha autorização dos participantes antes de testar em multiplayer. Consulte [docs/controller-and-test-mode.md](docs/controller-and-test-mode.md).



## Estrutura

```text
.github/workflows/build-windows.yml
docs/anim-tester-match-gate.lua
docs/controller-and-test-mode.md
mods/anim-tester/main.lua
mods/speedometer/main.lua
src/AnimTesterLauncher/
  AnimTesterLauncher.csproj
  Program.cs
  MainForm.cs
  app.manifest
  Services/
    GameLauncher.cs
    ModInstaller.cs
    Sm64CoopDxPaths.cs
    GameProcessMonitor.cs
    GitHubModLoader.cs
AnimTesterLauncher.sln
```

## Referências técnicas

- [Lua hooks do SM64CoopDX](https://github.com/coop-deluxe/sm64coopdx/blob/main/docs/lua/guides/hooks.md)
- [Guia oficial do ModFS](https://github.com/coop-deluxe/sm64coopdx/blob/main/docs/lua/guides/modfs.md)
- [Inicialização do ambiente Lua no SM64CoopDX](https://github.com/coop-deluxe/sm64coopdx/blob/main/src/pc/lua/smlua.c)
- [Estrutura NetworkPlayer](https://github.com/coop-deluxe/sm64coopdx/blob/main/src/pc/network/network_player.h)
- [Resolução do diretório de usuário no Windows](https://github.com/coop-deluxe/sm64coopdx/blob/main/src/pc/platform.c)

O Launcher não injeta DLL nem altera a memória do processo. O Speedometer usa apenas um hook Lua de HUD e consulta o estado local do Mario; sua exibição não depende de informações da sala ou da sincronização multiplayer.
