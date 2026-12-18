# Votação de autorização do Anim-Tester

## Objetivo

O menu de teste de animações é uma função local. Antes de liberá-lo durante uma sessão multiplayer, o Anim-Tester pede autorização aos jogadores presentes.

## Como iniciar

1. O jogador que instalou o Anim-Tester entra na sala e espera a sincronização da área.
2. Digita `/anim-test` ou usa `Z + D-pad Down`.
3. O mod gera um código curto e mostra a linha que deve ser publicada no chat público.
4. O solicitante envia manualmente essa linha como uma mensagem normal do chat.

Exemplo de convite:

```text
!ANIMTEST 123456 | Local animation menu. Vote: !ANIMYES 123456 or !ANIMNO 123456
```

## Como votar

Cada participante pode enviar uma mensagem normal no chat público:

- Aprovar: `!ANIMYES 123456`
- Recusar: `!ANIMNO 123456`

O código precisa corresponder ao convite atual. Cada jogador pode votar apenas uma vez. A identidade do voto é obtida do jogador de rede associado à mensagem recebida, não do nome escrito no texto.

## Regra de aprovação

- O voto do solicitante é contado automaticamente como aprovação.
- São necessárias `ceil(0.75 × total de jogadores conectados)` aprovações.
- O prazo é de 30 segundos.
- Mensagens sem voto ou votos negativos não contam como aprovação.
- A votação é cancelada se alguém entrar ou sair durante a votação.
- Uma autorização concedida é revogada quando a composição da sala muda.
- Após a aprovação, o solicitante usa `/anim-test` novamente para abrir o menu.

## Por que a votação é feita por texto

O hook oficial `HOOK_ON_CHAT_MESSAGE` é chamado quando o SM64CoopDX processa mensagens globais recebidas. Assim, o cliente do solicitante pode observar as mensagens de voto dos outros participantes mesmo que eles não tenham instalado o Anim-Tester.

Já `djui_chat_message_create` apenas cria uma mensagem na interface local; não envia uma mensagem para a sala. O Lua API documentado também não fornece uma função para o launcher externo publicar mensagens no chat global. Por isso, a linha de convite precisa ser enviada manualmente pelo solicitante.

Os demais jogadores usam o chat normal e não precisam de EXE modificado, componente adicional ou instalação do Anim-Tester. Como não possuem o código do mod, a votação desses clientes é textual, não por botões A/B.

## Escopo e limitações

- A autorização vale apenas para o cliente que iniciou a votação.
- O launcher continua iniciando o executável original do SM64CoopDX.
- A votação não esconde o mod e não ignora a lista de mods ou as regras do host.
- O fluxo depende de uma versão do SM64CoopDX que ofereça `HOOK_ON_CHAT_MESSAGE`, além do suporte normal a Lua mods.
- A implementação foi baseada na API e no código-fonte oficial. Ainda precisa ser testada em uma sala multiplayer real para confirmar o comportamento em diferentes versões e configurações de rede.
