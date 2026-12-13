# Windows trust and signing

“Windows protected your PC” and “Unknown publisher” are Microsoft Defender SmartScreen messages. Slate's current portable builds are unsigned. Compilation and packaging alone cannot turn them into a trusted-publisher release.

Microsoft explains that SmartScreen checks downloaded applications and their digital signatures against reputation data. An established file, application, or certificate reputation avoids warnings; an unfamiliar application can still trigger a warning. See [Microsoft Defender SmartScreen](https://learn.microsoft.com/en-us/windows/security/operating-system-security/virus-and-threat-protection/microsoft-defender-smartscreen/).

For distribution, obtain a code-signing identity from a publicly trusted provider, complete the provider's publisher verification, and sign the final executable. A cloud signing service can also supply a verified signing identity. Signing identifies the publisher and allows reputation to accrue, but does not guarantee that a new app immediately stops showing SmartScreen warnings. Microsoft Store distribution is another route, with its own account, packaging, review, and submission requirements.

The included `scripts/Sign-Release.ps1` signs an existing executable using a trusted code-signing certificate already installed in the current user's Windows certificate store. It does not generate a certificate, change Windows security settings, or install trust roots. It requires the Windows SDK's `signtool.exe` and access to the certificate's private key/provider.

```powershell
./scripts/Sign-Release.ps1 -ExePath ./artifacts/win-x64/Slate.exe -CertificateThumbprint YOUR_CERTIFICATE_THUMBPRINT -SignToolPath 'C:/path/to/signtool.exe'
```

Alternatively, pass `-CertificateThumbprint` and `-SignToolPath` to `scripts/Publish.ps1` to sign before creating the ZIP. Signing must happen after publishing, and the signed executable must be verified and packaged afterwards. Keep private keys in their protected provider; never add them to the source archive.

No signing credential was supplied or used for the 1.2 build. The publisher warning is therefore still expected for this release.
