# Como contribuir

Obrigado por querer ajudar! O app é em português (a interface e os textos para quem usa); código e comentários são em
inglês.

## Compilar e testar

Windows 10 (2004+) ou 11, .NET 10 SDK; para o Android, JDK 17+ e Android SDK 35.

```powershell
dotnet build DynamicIsland.csproj -c Release
dotnet test tests\DynamicIsland.Tests\DynamicIsland.Tests.csproj -c Release

cd android
.\gradlew.bat testReleaseUnitTest assembleRelease
```

Sem `android\keystore.properties` o APK sai assinado com a chave de debug da sua máquina: serve para testar, mas não
atualiza por cima do app oficial.

O CI (`.github/workflows/ci.yml`) roda o build e os testes do PC e os testes e o APK do Android em cada push e pull
request. O PR precisa estar verde.

### Robôs testadores (opcional)

`tests\robos\loop.ps1 -SemAndroid -Robos marcos,carlos -Lote 1` põe personagens (feitos pela IA) conversando com o
Jarvis de verdade, sem mexer no PC (`DryRun`), e dá uma nota. Precisa de uma chave da Groq salva na ilha.

## Pull requests

- Uma mudança por PR, com teste quando der (`tests/DynamicIsland.Tests`, `android/app/src/test`).
- Siga o estilo do arquivo que você está mexendo. Texto que aparece para quem usa: português do Brasil, curto e direto.
- Nunca coloque chave, token ou senha no código, nos testes ou em prints. Chaves ficam só no PC de cada um (DPAPI).
- Anote a mudança em `CHANGELOG.md`, na seção **Não lançado**.
- Mudanças de segurança: leia o [SECURITY.md](SECURITY.md). Falhas de segurança se avisam pelo aviso privado do GitHub,
  não em issue.

## Lançar uma versão (mantenedor)

As releases saem **só do PC do mantenedor**, porque é lá que ficam a chave que assina as atualizações e a do Android:

1. Suba a versão em `DynamicIsland.csproj` (`<Version>`) e, se o Android mudou, `versionCode`/`versionName` em
   `android/app/build.gradle.kts`.
2. Mova o que está em **Não lançado** no `CHANGELOG.md` para a versão nova; atualize o README se mudou algo visível.
3. Escreva as notas (o texto da release) com a linha `versionCode: N`.
4. `pwsh tools\release.ps1 -Notes notas.md -DryRun` e, se tudo passar, sem `-DryRun`.

O script testa tudo, compila os dois executáveis e o APK, escreve e assina o `SHA256SUMS.txt`, confere a assinatura com
a chave pública do `Services/Updater.cs`, publica e depois baixa de volta para conferir os digests e a assinatura.
O workflow "Release build check" do GitHub só compila e testa: ele não publica, porque uma release sem
`SHA256SUMS.sig` seria ignorada pelo atualizador.

Backup e rotação das chaves: [SECURITY.md](SECURITY.md#chave-de-release-para-quem-mantém-o-projeto).

## Licença

Ao contribuir, você concorda que o seu código fica sob a [licença MIT](LICENSE) do projeto.
