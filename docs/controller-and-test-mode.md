# Controller e modo de teste

## Recursos incluídos nesta versão

- O Launcher procura o processo `sm64coopdx.exe` uma vez por segundo e mostra PID e título da janela.
- O botão **Focar jogo** tenta restaurar e trazer a janela do SM64CoopDX para frente.
- **Iniciar SM64CoopDX** inicia sem qualquer download remoto.
- **Atualizar mods + iniciar jogo** verifica e baixa os dois scripts; se o download falhar, o jogo ainda é iniciado e o erro fica registrado em `%LocalAppData%\\AnimTesterLauncher\\launcher.log`.
- **Simular 100% no Launcher** executa uma simulação isolada da interface do EXE. O resultado não é enviado ao jogo e não conta como consentimento real.
- **Copiar comando para teste solo** copia `/anim-test-simulate-approval` para a área de transferência e tenta focar o jogo.
- No Lua, o comando de teste só concede aprovação simulada quando a partida está sincronizada e existe exatamente um jogador conectado. Se houver mais participantes, ele recusa a simulação e mantém a votação pública normal de 75%.
- O Speedometer aguarda `gNetworkPlayers[0].connected`, `currLevelSyncValid` e `currAreaSyncValid`; assim, seu HUD só aparece depois da entrada e sincronização na sala.

## Por que ainda não há controle direto do Lua pelo EXE

O runtime Lua do SM64CoopDX é sandboxed no build normal. Em `src/pc/lua/smlua.c`, o cliente carrega as bibliotecas base, math, string, table, coroutine e utf8. As bibliotecas `io`, `os`, `package` e `debug` ficam dentro de `#if defined(DEVELOPMENT) && defined(LUA_UNSAFE)`. Portanto, um mod Lua padrão não pode simplesmente abrir um named pipe, socket ou arquivo de comando externo.

O ModFS documentado pelo jogo é um armazenamento sandboxed separado por mod e salvo em arquivos `.modfs`. Ele serve para dados do próprio mod; não é um canal de controle externo em tempo real.

Por isso, o Launcher não finge que um botão local já executa comandos Lua. O comando de teste é copiado para o usuário colar no chat. Para controle direto e bidirecional, seria necessário implementar e manter uma ponte nativa dentro de uma build própria do SM64CoopDX (por exemplo, um named pipe local com mensagens validadas e permissões explícitas). Essa ponte não está incluída nesta versão.

## Limites de segurança e multiplayer

- Esta versão não injeta código no processo nem altera sua memória.
- A simulação da interface do Launcher não produz votos, não publica mensagens e não libera o Anim-Tester no jogo.
- O comando Lua de simulação é restrito a uma sala sincronizada com um único jogador conectado.
- Quando há mais de um jogador, a autorização depende da votação real de 75% já implementada.
- A autorização real continua local ao jogador que iniciou a votação e expira quando a composição da sala muda.
- O Launcher não esconde mods, não ignora a lista de mods do host e não tenta contornar regras do servidor.

## Próxima etapa arquitetural

Se no futuro for criada uma build própria do cliente, a ponte nativa deverá ter um protocolo versionado, comandos permitidos por lista, identificadores de solicitação, respostas explícitas, escopo somente local e registro visível de cada ação. Recursos multiplayer devem continuar usando aprovação verificável de cada participante; uma simulação nunca pode ser apresentada como consentimento real.


## Carregamento remoto dos mods

O Launcher busca o arquivo de entrada do Anim-Tester e o arquivo de entrada do Speedometer em URLs raw do GitHub presas a commits imutáveis. Antes da instalação, confere o Git blob ID esperado e os marcadores estruturais do script. Os downloads dos dois arquivos são concluídos e validados antes de substituir qualquer `main.lua` instalado.

O EXE não interpreta nem executa Lua por conta própria e não injeta uma DLL no jogo. Ele coloca cada script em sua pasta independente (`AppData/.../mods/anim-tester` e `AppData/.../mods/speedometer`); o SM64CoopDX carrega os scripts pelo sistema normal de mods depois que cada um é habilitado em **Mods & Gamemodes**. Isso testa o caminho GitHub → Launcher → pasta de mods → carregador Lua do jogo.

O Speedometer foi mantido como HUD independente. Seu único hook é `HOOK_ON_HUD_RENDER`; não usa hooks de ação e não modifica movimento, velocidade ou estados do Mario. O usuário precisa habilitar o mod Speedometer uma vez em Mods & Gamemodes; depois o HUD ativa e desativa automaticamente conforme a conexão e a sincronização da sala.
