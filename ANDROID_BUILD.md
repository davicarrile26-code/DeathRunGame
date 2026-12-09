# Build Android do DeathRunGame

O workflow `.github/workflows/android-apk.yml` compila o projeto com Unity 2022.3.10f1 e gera o artefato `DeathRunGame-Android-APK`.

## 1. Preparar a licença Unity

Para uma licença Personal:

1. Abra o Unity Hub e entre na conta que será usada no build.
2. Vá em **Preferences > Licenses > Add** e ative **Get a free Personal license**.
3. No Windows, o arquivo costuma ficar em `C:\ProgramData\Unity\Unity_lic.ulf`.
4. Abra o arquivo e copie todo o conteúdo para o GitHub Secret `UNITY_LICENSE`.
5. Crie também os Secrets `UNITY_EMAIL` e `UNITY_PASSWORD` com as credenciais da conta Unity.

Para uma licença Professional, configure `UNITY_EMAIL`, `UNITY_PASSWORD` e `UNITY_SERIAL` (serial da licença).

## 2. Criar a chave de assinatura Android

Não envie o arquivo keystore para o repositório. Gere uma chave privada no seu computador e guarde uma cópia segura: ela será necessária para assinar futuras atualizações com a mesma identidade.

No PowerShell, execute:

```powershell
keytool -genkeypair -v -keystore deathrun-upload.keystore -alias deathrun -keyalg RSA -keysize 2048 -validity 10000
```

Guarde a senha do keystore e a senha da chave. Para simplificar, você pode definir a mesma senha para as duas quando o keytool perguntar.

Copie o arquivo em Base64 para a área de transferência:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD\deathrun-upload.keystore")) | Set-Clipboard
```

No GitHub, adicione estes Actions Secrets:

- `ANDROID_KEYSTORE_BASE64`: conteúdo Base64 copiado
- `ANDROID_KEYSTORE_PASS`: senha do keystore
- `ANDROID_KEYALIAS_PASS`: senha da chave do alias `deathrun`

## 3. Habilitar a assinatura personalizada no Unity

Em **Edit > Project Settings > Player > Android > Publishing Settings**, habilite **Custom Keystore**. Use o arquivo `deathrun-upload.keystore` e o alias `deathrun`. O workflow fornece o arquivo e as senhas durante o build.

## 4. Executar a compilação

Depois de cadastrar os Secrets, abra **Actions > Build and sign DeathRunGame APK** e clique em **Run workflow** na branch `Backup`.

Quando terminar, baixe o artefato **DeathRunGame-Android-APK** na execução concluída.

## Importante

- A chave privada não deve ser enviada ao GitHub, nem mesmo em um repositório privado.
- Guarde o keystore e as senhas em um local seguro. Perder essa chave impede assinar atualizações compatíveis com instalações feitas com essa chave.
- O workflow verifica se os Secrets necessários existem e interrompe o build com uma mensagem clara quando faltam.
