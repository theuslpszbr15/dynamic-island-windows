# Roadmap

Estado em 08/12/2026: PC **1.9.45**, app Android **1.5.16** (versionCode 28). O que já saiu está no
[CHANGELOG.md](CHANGELOG.md).

## Em desenvolvimento (não faz parte da versão atual)

- **Conversar com o Claude Code dentro da ilha** (aba Agentes): ainda não funciona como deveria. Hoje a ilha só mostra
  o que os agentes fazem e responde Permitir/Negar; o Chat do Jarvis nas Configurações não muda.

## Experimental (funciona, mas ainda sem teste amplo)

- **Repasse público** (`wss://dynamic-island-relay.dynamic-island-relay.workers.dev`) para usar o celular fora de casa:
  ainda falta um teste completo no 4G. Quem quiser garantia cria o próprio repasse.
- **Jarvis usando o computador** (mouse e teclado): desligado por padrão, lento e sujeito ao limite grátis das IAs.

## Para testar antes de divulgar

- Atualização automática de ponta a ponta: instalar a versão anterior e ver a nova entrar sozinha.
- Android: instalação limpa, atualização por cima, pareamento por QR, Ctrl+C, arquivos e aprovação com a digital.
- Barras de volume e brilho em monitores com escalas diferentes e em tela cheia.
- winget: o manifesto em `winget/` está na 1.9.44 e passa no `winget validate`, mas ainda não foi enviado ao
  repositório oficial (`microsoft/winget-pkgs`); até lá, não divulgar `winget install`.

## Ideias e pendências

- Assinar o executável com certificado Authenticode (hoje o SmartScreen avisa na primeira vez).
- Atualizações fora do GitHub (para o caso de o repositório ficar privado).
- Playlists do Spotify pela Web API (OAuth).
- Religamento automático do serviço de acessibilidade no Android.
- Mandar mensagem no Slack/Teams pelo Jarvis (tentado em 07/12/2026 e retirado: lento e pouco confiável).
