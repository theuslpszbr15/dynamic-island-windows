# Roadmap

Estado em 29/11/2026: PC 1.9.32. O app Android continua com o número 1.5.11 até sair um APK assinado com a chave
do projeto; as mudanças de Android abaixo já estão no código e entram nesse APK.

## Entrou na 1.9.32

- Barras laterais de volume (só o Spotify) e brilho, no atalho `Ctrl+Alt+B`. Elas substituem a coluna de volume
  que ficava na página de mídia da ilha.
- Volume do Spotify: ao arrastar rápido, o último valor é o que vale.
- Busca das Configurações mais rápida (o índice é montado uma vez por busca e a digitação espera uma pausa curta).
- Android: erro ao criar a ilha flutuante não derruba o app; se a janela por cima da barra de status falhar, usa a
  sobreposição comum, e o serviço fica em primeiro plano enquanto a ilha está ligada.

## Em desenvolvimento (fora desta versão)

- **Conversar com o Claude Code dentro da ilha** (aba Agentes): ainda não funciona como deveria e não faz parte
  desta versão. O Chat do Jarvis nas Configurações não muda.

## Para testar

- Barras de volume e brilho em monitores com escalas diferentes e em tela cheia.
- Ilha do Android com o serviço de acessibilidade ligado, em celular de verdade.

## Ideias e pendências

- Reaplicar o religamento automático do serviço de acessibilidade no Android.
- Atualizações fora do GitHub (para o caso de o repositório ficar privado).
- Relay público sem chave no QR: falta publicar e testar no 4G.
- Playlists do Spotify pela Web API (OAuth).
