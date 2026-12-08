# Changelog

Todas as mudanças importantes do Dynamic Island para Windows (e do app Android que vai junto).
Formato baseado no [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/); as versões seguem
`PC MAJOR.MINOR.PATCH` e o app Android tem número próprio (`versionCode`).

## [Não lançado]

## [1.9.45] - 2026-12-08

### Segurança
- O repasse público agora roda na conta Cloudflare do autor (`dynamic-island-relay.dynamic-island-relay.workers.dev`).
  O endereço anterior era de outra pessoa. Celulares já pareados aprendem o novo endereço sozinhos na próxima vez que
  se ligam ao PC; se o celular estiver fora de casa, ele volta a funcionar depois de uma ligação no Wi-Fi de casa (ou
  escaneie o QR de novo).

## [1.9.44] - 2026-12-08

### Alterado
- Releases saem só do PC do mantenedor com `tools/release.ps1`: compila, testa, assina o `SHA256SUMS.txt`
  (`SHA256SUMS.sig`), publica e confere de volta os digests do GitHub e a assinatura. O workflow "Release build check"
  só compila e testa; não publica mais nada (uma release sem `.sig` seria ignorada pelo atualizador).
- O exe completo volta a sair comprimido (como no CI), com os mesmos tamanhos do README.
- CI também compila o APK de release.

### Documentação
- `SECURITY.md`, `CONTRIBUTING.md` e este `CHANGELOG.md`.
- README: o que é experimental, o repasse público e seus limites, o aviso do SmartScreen e como conferir o SHA-256.

## [1.9.43] - 2026-12-07

### Corrigido
- A ilha não fica mais cortada quando o Jarvis termina de usar o computador (texto cortado, botões sumindo).
- Olhar a tela não para no limite da Groq: tenta o outro modelo de visão e depois o Google Gemini.

## [1.9.42] - 2026-12-07

### Adicionado
- Aviso único quando uma IA recusa a chave salva, com o botão **Pegar nova**.

### Alterado
- Jarvis não diz que fez algo sem ter chamado uma ferramenta: ganha uma segunda chance de fazer ou admite.
- Print com algo circulado ou escondido usa as ferramentas de print, não scripts.
- Scripts gravam uma cópia em vez de alterar arquivos do usuário; script negado explica como permitir.

## [1.9.41] - 2026-12-07 · Android 1.5.16 (28)

### Adicionado
- **Pegar chave grátis** no primeiro uso: abre a página da IA e salva sozinha a chave copiada.
- Jarvis lê e resume a página aberta no navegador.
- Histórico do Ctrl+C do PC no celular (Histórico → Copiados do PC).
- Modo foco com música.

### Segurança
- **Atualizações assinadas:** só instala uma versão cujo `SHA256SUMS.txt` tenha a assinatura ECDSA P-256 da chave de
  release (`SHA256SUMS.sig`) e cujo hash bata com o digest do GitHub.
- Chaves e tokens copiados não entram no histórico nem vão para o celular.
- App Android assinado com a chave própria do projeto (quem tinha versão anterior reinstala uma vez).

### Corrigido
- Resposta que não é JSON (filtro de rede) passa para a próxima IA.
- Menos processador com a ilha parada (animações com menos quadros).

## [1.9.40] - 2026-12-03

### Corrigido
- Um chat do VS Code aparece uma vez só na lista de agentes; sessões esquecidas somem sozinhas.

## [1.9.39] - 2026-12-03 · Android 1.5.15 (27)

### Segurança
- Jarvis pergunta antes de abrir links que podem levar dados; não mexe em AppData, `.ssh`, `.git`, `.env` e arquivos de
  senha/token; anexos só de arquivos locais; o log não guarda o texto de erro das IAs; conversa e memória sem cópia `.bak`;
  agenda só por https; modo de teste que aprova sozinho só para desenvolvimento.
- Android: com o celular bloqueado só aparecem pedidos dos agentes; senhas copiadas de gerenciadores não vão para o PC.

## [1.9.38] - 2026-12-03 · Android 1.5.14 (26)

### Adicionado
- Apagar recebidos no celular (seleção com toque longo).
- Mais um modelo da Groq antes das IAs reservas; espera e tenta de novo quando todas estão no limite.

### Corrigido
- Tradução, texto da tela e respostas do Jarvis ficam por cima dos avisos dos agentes.

## [1.9.37] - 2026-12-02

### Adicionado
- Arquivos de diagnóstico de travamento em `%APPDATA%\DynamicIsland\crash` (os 3 mais novos).

### Segurança
- Limite de pedidos por celular conectado.
- Jarvis pergunta antes de digitar quando o Windows não diz se o campo é de senha.

## [1.9.36] - 2026-12-01

### Corrigido
- Menu da bandeja não abre mais a janela de erro do .NET por causa da acessibilidade do Windows.

## [1.9.35] - 2026-12-01

### Adicionado
- Personalidades do Jarvis, achar arquivo pelo conteúdo, editar print pelo Jarvis, medidor de jogo com ping.

### Segurança
- Link de arquivo vindo do Jarvis nunca executa programa; abre a pasta.

## [1.9.34] - 2026-12-01 · Android 1.5.13 (25)

### Adicionado
- IAs reservas (Gemini, GitHub Models, Mistral, OpenRouter, Cerebras), "me avisa quando terminar", achar arquivo,
  ler em voz alta (`Ctrl+Alt+R`), ilha maior (até 150%), bloco e widget do Jarvis no Android.

## [1.9.33] - 2026-11-30 · Android 1.5.12 (24)

### Adicionado
- Bateria do celular na ilha, achar o celular, prints automáticos para o celular, chat do Jarvis no celular,
  vários PCs salvos, "Bom dia", visão de imagens, agendamentos e rotinas com nome.

## [1.9.32] - 2026-11-29

### Adicionado
- Barras laterais de volume (Spotify) e brilho (`Ctrl+Alt+B`); busca das Configurações mais rápida.

[Não lançado]: https://github.com/theuslpszbr15/dynamic-island-windows/compare/v1.9.45...HEAD
[1.9.45]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.45
[1.9.44]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.44
[1.9.43]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.43
[1.9.42]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.42
[1.9.41]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.41
[1.9.40]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.40
[1.9.39]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.39
[1.9.38]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.38
[1.9.37]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.37
[1.9.36]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.36
[1.9.35]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.35
[1.9.34]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.34
[1.9.33]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.33
[1.9.32]: https://github.com/theuslpszbr15/dynamic-island-windows/releases/tag/v1.9.32
