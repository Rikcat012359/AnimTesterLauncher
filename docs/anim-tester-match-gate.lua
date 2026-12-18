-- REFERÊNCIA DE INTEGRAÇÃO — não é um mod substituto.
-- Mescle a lógica abaixo no Anim-Tester original, preservando o restante do código.
-- O mod continua sendo carregado pelo sistema normal do SM64CoopDX. Este estado
-- apenas bloqueia os controles até a área da partida estar sincronizada.

local animTesterMatchReady = false

local function anim_tester_match_is_ready()
    return animTesterMatchReady
end

local function anim_tester_try_enable_after_sync()
    local np = gNetworkPlayers and gNetworkPlayers[0]
    if np ~= nil and np.currLevelSyncValid and np.currAreaSyncValid then
        animTesterMatchReady = true
    end
end

-- Clientes: informa que a entrada na partida terminou. O hook não é chamado
-- para o host, por isso também usamos HOOK_ON_SYNC_VALID abaixo.
hook_event(HOOK_JOINED_GAME, anim_tester_try_enable_after_sync)

-- Host e cliente: a área atual terminou de sincronizar.
hook_event(HOOK_ON_SYNC_VALID, anim_tester_try_enable_after_sync)

-- Bloqueie novamente enquanto uma nova área está sendo carregada.
hook_event(HOOK_ON_LEVEL_INIT, function()
    animTesterMatchReady = false
end)

hook_event(HOOK_ON_CLEAR_AREAS, function()
    animTesterMatchReady = false
end)

-- Integração necessária no Anim-Tester original:
-- 1. No começo de enter_anim_test(id), retornar sem iniciar se não estiver pronto.
-- 2. No começo do callback de /anim-test, retornar com aviso se não estiver pronto.
-- 3. No começo do HOOK_BEFORE_MARIO_UPDATE, ignorar os controles do teste se não estiver pronto.
-- 4. No HOOK_ON_HUD_RENDER, não desenhar o HUD do teste se não estiver pronto.
-- 5. Não remover hooks, tabelas, animações nem comandos originais.
--
-- Use anim_tester_match_is_ready() como condição nos pontos acima.
