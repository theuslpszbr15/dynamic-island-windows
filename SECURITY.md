# Segurança e privacidade

Resumo em inglês no fim do arquivo.

## Como avisar de uma falha

Não abra uma issue pública. Use **Security → Report a vulnerability** neste repositório (aviso privado do GitHub)
ou mande os detalhes pelo GitHub para [@theuslpszbr15](https://github.com/theuslpszbr15). Diga a versão (Configurações →
Atualizações e sobre), o que fez e o que aconteceu. A resposta vem em até 7 dias; a correção sai numa versão nova e
entra no [CHANGELOG.md](CHANGELOG.md).

Versões que recebem correção: só a mais recente (a ilha se atualiza sozinha).

## O que o app coleta

Nada vai para o autor: **sem telemetria, sem conta, sem anúncio**. O que sai do PC vai só para os serviços que você usa:

| Para onde | Quando | O que vai |
|---|---|---|
| IA que você configurou (Groq e, se tiver chave, Gemini, GitHub Models, Mistral, OpenRouter, Cerebras) | Quando você fala com o Jarvis, dita ou traduz | Seu pedido, a conversa recente, a memória do Jarvis e o resultado das ferramentas (texto da tela pelo OCR, texto da página aberta, conteúdo de arquivo que ele leu). No uso do computador, **um print da tela a cada passo**. |
| GitHub (API pública) | Ao procurar atualizações e no GitHub na ilha | Nada pessoal; com token, o que o token permite ler |
| lrclib.net, wttr.in | Letras e clima | Nome da música; cidade |
| Repasse público (Cloudflare) | Celular fora de casa | Só bytes cifrados (TLS ponta a ponta entre PC e celular) e o nome da sala (SHA-256 do código de pareamento) |
| Seu link iCal | Agenda | A requisição ao link que você colou |

Cada provedor de IA tem a sua própria política de dados; a ilha não controla o que eles guardam.

## Onde ficam os dados

Tudo no seu usuário do Windows:

| Caminho | O que é | Protegido |
|---|---|---|
| `%APPDATA%\DynamicIsland\*.bin` (`groq.bin`, `gemini.bin`, `github.bin`…) | Chaves das IAs e tokens | DPAPI (só o seu usuário neste PC abre) |
| `%APPDATA%\DynamicIsland\phone-link.bin` | Certificado e segredo do pareamento com o celular | DPAPI |
| `%APPDATA%\DynamicIsland\transfers.bin`, `clipboard-pinned.bin` | Histórico de envios e itens fixados da área de transferência | DPAPI |
| `%APPDATA%\DynamicIsland\settings.json` (+ `.bak`) | Configurações, rotinas e agendamentos | texto |
| `%APPDATA%\DynamicIsland\jarvis-conversa.json`, `jarvis-memoria.json` | Conversa e memória permanente do Jarvis | texto |
| `%APPDATA%\DynamicIsland\error.log` (+ `.old`) | Log de erros, até 1 MB | texto (não guarda o texto das respostas das IAs) |
| `%APPDATA%\DynamicIsland\crash\*.dmp` | Diagnóstico de travamento (os 3 mais novos) | **não**: é um retrato da memória do processo e pode conter textos e chaves em uso |
| `%LOCALAPPDATA%\DynamicIsland\` | Ilha instalada e IA/voz locais (se baixou) | — |
| `Documentos\Jarvis`, `Downloads\Dynamic Island`, pasta de Capturas de tela | Textos que o Jarvis escreveu, arquivos recebidos do celular, prints | — |

O histórico normal da área de transferência fica só na memória. Chaves e tokens copiados nunca entram nele nem vão
para o celular; gerenciadores de senha que pedem sigilo são ignorados.

### Como apagar

- Conversa e memória do Jarvis: Configurações → Jarvis (IA) → *Esquecer tudo*.
- Uma chave: apague o campo dela em Configurações → Jarvis (IA) e salve.
- Tudo: desinstale (Configurações do Windows → Aplicativos) e apague as pastas `%APPDATA%\DynamicIsland` e
  `%LOCALAPPDATA%\DynamicIsland`. A desinstalação remove o programa, o atalho e os hooks, mas **não apaga os seus dados**.
- No celular: Ajustes do Android → Apps → Dynamic Island → Armazenamento → Limpar dados.
- Crash dumps: apague `%APPDATA%\DynamicIsland\crash` quando quiser; antes de mandar um para alguém, lembre que ele pode
  ter dados seus.

## Jarvis usando o computador

É **experimental e vem desligado** (Configurações → Jarvis (IA) → Controle do computador).

- Cada passo manda um print da tela (sem a ilha) para a IA, que decide o próximo clique ou tecla.
- **Esc** em qualquer app ou **Parar** na ilha interrompe na hora.
- **Nunca digita em campo de senha**: se o Windows diz que o campo é de senha, ou o texto parece senha ou código, ele para.
  Se o Windows não diz o que é o campo, ele pede aprovação (e no modo "Nunca", para).
- Aprovação: o padrão é **Antes de cada ação**. Em **Só nas importantes**, digitar, Enter e cliques em comprar,
  enviar, excluir e parecidos pedem o seu OK. Em **Nunca (sempre permitir)** ele age sozinho: use só se souber o risco.
- Limites: **20 passos ou 5 minutos** por tarefa. Um pedido ao Jarvis usa no máximo **14 rodadas de ferramentas**;
  o uso do computador é uma delas, com os seus próprios 20 passos.
- **Injeção de prompt:** um site ou documento na tela pode ter texto escrito para enganar a IA ("ignore as instruções
  e…"). As travas acima (aprovação, Esc, nada de senha, limites) existem por isso. Não deixe o modo "Nunca"
  ligado em telas com conteúdo de terceiros (e-mails, sites, chats).

Outras travas do Jarvis, valendo sempre:
- Scripts do PowerShell só rodam depois que você lê o código inteiro e permite.
- Links que podem levar dados para outro site pedem confirmação.
- Não lê nem mexe em `AppData`, `.ssh`, `.git`, `.env` e arquivos com "senha" ou "token" no nome.
- Para mudar um arquivo seu, grava uma cópia ao lado, a não ser que você peça para alterar o original.

## Atualizações

- A ilha procura atualizações no GitHub e só instala uma versão se:
  1. o `SHA256SUMS.txt` da release tiver assinatura válida (`SHA256SUMS.sig`, ECDSA P-256) da chave de release, cuja
     parte pública está em `Services/Updater.cs`;
  2. o SHA-256 do arquivo baixado bater com essa lista e com o digest que o GitHub informa.
- O executável **não tem assinatura Authenticode** (certificado pago). Por isso o SmartScreen avisa na primeira vez, e a
  checagem de "mesmo publicador" do Authenticode só passa a valer quando houver um certificado: hoje quem garante a
  origem é a assinatura do `SHA256SUMS.txt`. Para conferir à mão, compare `Get-FileHash <arquivo> -Algorithm SHA256`
  com o `SHA256SUMS.txt` da release.
- O APK é assinado com a chave própria do projeto (desde o 1.5.16).

### Chave de release (para quem mantém o projeto)

- Privada: `%APPDATA%\DynamicIsland-dev\release-key.bin`, cifrada com DPAPI do usuário do mantenedor. Pública:
  `release-key.pub` ao lado e embutida em `Services/Updater.cs`.
- Releases saem só com `tools/release.ps1` (veja [CONTRIBUTING.md](CONTRIBUTING.md)): ele assina e depois confere a
  assinatura publicada com a chave do `Updater.cs`.
- **Backup:** DPAPI não abre em outro PC nem em outro usuário. Faça um backup protegido por senha com
  `pwsh tools\export-release-key.ps1` e guarde o arquivo e a senha fora do PC (pendrive guardado, cofre de senhas).
  Faça o mesmo com `%APPDATA%\DynamicIsland-dev\android-release.jks` e as senhas de `android\keystore.properties`:
  sem a chave do Android não dá para atualizar o app por cima.
- **Rotação** (chave vazada ou perdida): a ilha confia numa chave só. Para trocar, gere a nova, ponha a parte pública
  no `Updater.cs` e publique **essa versão assinada com a chave antiga**; a partir da seguinte, assine com a nova.
  Se a antiga se perdeu de vez, quem já instalou precisa baixar a versão nova à mão uma vez.

## Celular

- Pareamento por QR com o certificado do PC fixado (TLS com *pinning*) e um segredo; a ilha só escuta na rede local
  e só com a opção ligada.
- Fora de casa, o repasse vê só bytes cifrados. O repasse público tem limites (veja o README) e é experimental.
- Com o celular bloqueado, o app só mostra os pedidos dos agentes; Permitir e ações no PC pedem a digital.

---

## English summary

- **Report a vulnerability** privately via *Security → Report a vulnerability* on this repository, not in a public issue.
- **No telemetry, no account.** Data leaves the PC only for services you use: your AI provider (your request, recent
  conversation, tool results such as on-screen OCR text or page text, and, during computer use, a screenshot per step),
  GitHub (updates), lrclib.net and wttr.in, and the relay (encrypted bytes only).
- **Where data lives:** `%APPDATA%\DynamicIsland` (API keys and pairing secrets in DPAPI-protected `*.bin` files;
  settings, Jarvis conversation and memory in plain JSON; `error.log` up to 1 MB; up to 3 crash dumps in `crash\`,
  which may contain secrets that were in memory). Uninstalling keeps these folders: delete them to remove everything.
- **Computer use** is experimental and off by default; Esc stops it; it never types into password fields; by default
  every action needs your approval; 20 steps or 5 minutes per task; 14 tool rounds per Jarvis request. Content on
  screen can attempt prompt injection: don't use the "never ask" mode around third-party content.
- **Updates** install only when `SHA256SUMS.txt` carries a valid ECDSA P-256 signature from the release key (public
  half in `Services/Updater.cs`) and the file's SHA-256 matches. The exe has no Authenticode signature, so SmartScreen
  warns once; verify manually with `Get-FileHash`.
