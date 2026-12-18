# Anim-Tester Launcher

Launcher leve para Windows que inicia o executável original do SM64CoopDX e instala o Anim-Tester na pasta de mods do usuário.

## Incluído

- Launcher Windows Forms em .NET 8.
- Seleção da pasta do jogo que contém `sm64coopdx.exe`.
- Detecção/validação da pasta de dados usada pelo SM64CoopDX em `%AppData%`.
- Salvamento das configurações em `%LocalAppData%\AnimTesterLauncher\settings.json`.
- Inicialização do executável original, sem modificá-lo.
- Instalação/atualização somente de `mods/anim-tester`, preservando os outros mods.
- Script completo do Anim-Tester fornecido pelo usuário em `mods/anim-tester/main.lua`.
- Gate de sincronização: comando, controles e HUD do Anim-Tester ficam indisponíveis até o jogador local estar conectado e a área atual estar sincronizada.
- Votação de autorização no chat público: 75% de aprovação, prazo de 30 segundos, um voto por jogador e expiração quando a composição da sala muda.
- Build self-contained Windows x64 pelo GitHub Actions.

## Como executar

1. Baixe o ZIP `AnimTesterLauncher-win-x64` em **Actions → Build Windows Launcher → Artifacts**.
2. Extraia o ZIP para uma pasta.
3. Abra `AnimTesterLauncher.exe`.
4. Selecione a pasta onde está `sm64coopdx.exe`.
5. Confirme a pasta AppData que o jogo realmente utiliza.
6. Clique em **Instalar / atualizar Anim-Tester** se quiser instalar antes de abrir o jogo.
7. Clique em **Iniciar SM64CoopDX**. O launcher também instala/atualiza o Anim-Tester automaticamente antes de abrir o jogo, sem alterar os outros mods.
8. No jogo, abra **Mods & Gamemodes** e habilite **Anim-Tester** na lista. Ao entrar na partida, o mod aguarda a sincronização da área.
9. Use `/anim-test` ou `Z + D-pad Down` para iniciar a solicitação de autorização.
10. O mod mostra uma linha pronta. Envie essa linha manualmente no chat público; os demais jogadores respondem com `!ANIMYES código` ou `!ANIMNO código`.
11. O teste só é liberado quando pelo menos 75% dos jogadores conectados aprovam. Depois da aprovação, use `/anim-test` novamente para abrir o menu.

A votação funciona com jogadores que usam o SM64CoopDX normal: eles não precisam instalar o Anim-Tester nem um EXE editado, pois votam com mensagens comuns do chat. O jogo não oferece uma API Lua para o launcher injetar mensagens globais automaticamente; por isso, o solicitante precisa publicar a linha exibida pelo mod. Consulte [docs/anim-tester-approval-vote.md](docs/anim-tester-approval-vote.md) para as regras completas.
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

## Estrutura

```text
.github/workflows/build-windows.yml
docs/anim-tester-match-gate.lua
mods/anim-tester/main.lua
src/AnimTesterLauncher/
  AnimTesterLauncher.csproj
  Program.cs
  MainForm.cs
  app.manifest
  Services/
    GameLauncher.cs
    ModInstaller.cs
    Sm64CoopDxPaths.cs
AnimTesterLauncher.sln
```

## Referências técnicas

- [Lua hooks do SM64CoopDX](https://github.com/coop-deluxe/sm64coopdx/blob/main/docs/lua/guides/hooks.md)
- [Estrutura NetworkPlayer](https://github.com/coop-deluxe/sm64coopdx/blob/main/src/pc/network/network_player.h)
- [Resolução do diretório de usuário no Windows](https://github.com/coop-deluxe/sm64coopdx/blob/main/src/pc/platform.c)

O launcher não altera o executável original nem tenta ocultar mods ou contornar regras de servidores. Use o mod apenas em servidores que permitam mods.
