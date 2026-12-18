# Anim-Tester Launcher

Launcher leve para Windows que inicia o executável original do SM64CoopDX e instala somente o diretório do mod Anim-Tester na pasta de mods que o jogo realmente utiliza.

## Estado atual

- O launcher Windows Forms está implementado em .NET 8.
- Seleciona a pasta do jogo que contém `sm64coopdx.exe`.
- Detecta e valida a pasta de dados do SM64CoopDX em `%AppData%`.
- Salva as pastas selecionadas em `%LocalAppData%\AnimTesterLauncher\settings.json`.
- Inicia o `sm64coopdx.exe` original, sem modificá-lo.
- Copia/atualiza somente `mods/anim-tester`, preservando os demais mods.
- O workflow do GitHub Actions compila o launcher para Windows x64 e publica um artefato.

**Dependência pendente:** o arquivo original completo `mods/anim-tester/main.lua` ainda precisa ser adicionado. O launcher não inventa um substituto parcial. Até esse arquivo ser incluído, o botão de instalação fica desabilitado e o artefato é apenas o launcher.

## Como usar quando o mod original estiver incluído

1. Baixe `AnimTesterLauncher.exe` em **Actions → Build Windows Launcher → Artifacts** (ou em Releases, quando houver uma versão publicada).
2. Extraia o arquivo ZIP do artefato para uma pasta.
3. Abra `AnimTesterLauncher.exe`.
4. Em **Selecionar...**, escolha a pasta onde está `sm64coopdx.exe`.
5. Escolha a pasta de dados indicada pelo launcher (normalmente `%AppData%\sm64coopdx`; instalações antigas podem usar `%AppData%\sm64ex-coop`).
6. Clique em **Instalar / atualizar Anim-Tester**.
7. Clique em **Iniciar SM64CoopDX**.

O jogo continua responsável por todos os menus, rede, carregamento e funções originais. O mod é carregado pelo sistema normal de mods do SM64CoopDX, não por injeção externa.

## Diretórios de dados

No Windows, o SM64CoopDX resolve sua pasta de usuário automaticamente. O launcher espelha a detecção documentada no código do jogo e recusa gravar em uma pasta arbitrária que o jogo não esteja lendo. Se houver dúvida, abra o jogo e confirme a pasta de dados usada antes de instalar.

## Ativação somente após entrar em uma partida

O arquivo `docs/anim-tester-match-gate.lua` é uma **referência de integração**, não um mod pronto nem um substituto de `main.lua`. Para impedir que os controles/HUD do Anim-Tester apareçam no menu principal, a condição de sincronização precisa ser integrada aos pontos correspondentes do script original, preservando os hooks, tabelas, comandos e controles originais.

O gate usa os eventos oficiais `HOOK_JOINED_GAME` e `HOOK_ON_SYNC_VALID`. O segundo também cobre o fluxo de host; o primeiro, isoladamente, não basta para isso. A integração ainda precisa ser validada dentro do SM64CoopDX.

O gate não oculta o mod nem contorna regras de servidores. Use-o apenas em partidas nas quais mods sejam permitidos.

## Compilar manualmente no Windows

Instale o [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) e execute no diretório do repositório:

```powershell
dotnet publish .\src\AnimTesterLauncher\AnimTesterLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

O executável publicado ficará em:

```
src/AnimTesterLauncher/bin/Release/net8.0-windows/win-x64/publish/
```

## Compilação pelo GitHub

1. Abra a aba **Actions** deste repositório.
2. Se o GitHub pedir, habilite os workflows para o repositório.
3. Selecione **Build Windows Launcher** e clique em **Run workflow**.
4. Abra a execução concluída.
5. Na seção **Artifacts**, baixe `AnimTesterLauncher-win-x64`.

O workflow também executa automaticamente em pushes para `main` e em Pull Requests.

## Estrutura

```text
.github/workflows/build-windows.yml
docs/anim-tester-match-gate.lua
mods/anim-tester/README.md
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

## Referências

- [Página oficial do Anim-Tester v1.2, por wibblus](https://mods.sm64coopdx.com/mods/anim-tester.206/)
- [Documentação Lua do SM64CoopDX](https://github.com/coop-deluxe/sm64coopdx/blob/main/docs/lua/lua.md)
- [Guia de hooks Lua](https://github.com/coop-deluxe/sm64coopdx/blob/main/docs/lua/guides/hooks.md)
- [Resolução do diretório de usuário no Windows](https://github.com/coop-deluxe/sm64coopdx/blob/main/src/pc/platform.c)
- [Estrutura de NetworkPlayer](https://github.com/coop-deluxe/sm64coopdx/blob/main/src/pc/network/network_player.h)
