# Anim-Tester

O script completo está em `main.lua`. Ele mantém a tabela de animações, seleção de mãos/olhos, pausa por quadro, comandos e HUD do Anim-Tester.

## Ativação

O teste fica bloqueado até que o jogador local esteja conectado e a área atual esteja sincronizada. A implementação usa `HOOK_ON_SYNC_VALID` e `HOOK_JOINED_GAME`, e fecha o acesso novamente durante a transição/descarregamento de áreas. O hook de entrada é complementar: o host é liberado pelo evento de sincronização da área.

Depois de entrar na partida e aguardar a sincronização, use `/anim-test` ou `Z + D-pad Down`.

O arquivo contém também algumas correções defensivas sem alterar a finalidade do mod: valores padrão de mãos/olhos usam as constantes correspondentes, os índices numéricos são normalizados, e os nomes de animação/estados têm fallback no HUD.

Créditos do Anim-Tester original: wibblus.
