# Match synchronization gate

A lógica de bloqueio está integrada diretamente em `mods/anim-tester/main.lua`.

Este arquivo é mantido apenas como referência histórica. Não é necessário copiá-lo nem carregá-lo como um segundo mod.

A liberação exige que `gNetworkPlayers[0]` esteja conectado e que `currLevelSyncValid` e `currAreaSyncValid` sejam verdadeiros. `HOOK_JOINED_GAME` cobre clientes; `HOOK_ON_SYNC_VALID` também cobre o host, pois o hook JOINED_GAME não é chamado para o host.

A porta é fechada em `HOOK_ON_LEVEL_INIT`, `HOOK_ON_CLEAR_AREAS` e quando o jogador perde a conexão/sincronização. Isso controla a disponibilidade do comando, dos controles e do HUD. Não oculta o mod nem contorna regras de servidores.
