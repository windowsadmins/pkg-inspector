# Signatures and Verification

The signature badge in Package Inspector means different things for different formats.
This page says exactly what each value proves, what it does not, and what to run
instead when you need more.

## What the badge actually means

The badge reads **Signed**, **Not verified** or **Unsigned**. Only an MSI can show
**Signed**.

### MSI — Authenticode verification

The signer certificate is read from the file, and the file is then verified with
`WinVerifyTrust`:

| Result | Badge |
|---|---|
| Windows accepts the signature for this file | **Signed**, with the certificate subject |
| A certificate is present but does not verify | **Not verified**, with the subject as the claimed signer |
| No certificate can be read | **Unsigned** |

Verification uses the trust settings of the machine you inspect on. Certificate
revocation is not looked up, and nothing is fetched from the network, so a revoked
certificate can still show **Signed**. No timestamp details are displayed, and local
WDAC or AppLocker policy is not consulted.

### nupkg and pkg — a claim in `build-info.yaml`

For ZIP-based packages nothing can be verified. A `.pkg` records its signature only in
`build-info.yaml`, and its `signed_hash` is a plain hash that is not made with the
certificate's key. The inspector reports what the package claims:

| In `build-info.yaml` | Effect |
|---|---|
| `signature:` block with `certificate.subject` | **Not verified**, with the claimed signer |
| Older flat key `certificate_subject:` | **Not verified**, with the claimed signer |
| Older flat key `signed_at:` or `certificate_hash:` alone | **Not verified** in the GUI; `-g` reports not signed |
| None of these | **Unsigned** |

`pkginspector -g` follows the same rule and prints `Unverified|...`, never `Signed|...`.
Anyone who can edit a text file inside the archive can write these keys, so read them
as "the build system claims it signed this".

A real NuGet package signature — the `.signature.p7s` entry that `nuget verify`
checks — is never read. Packages properly signed for nuget.org display as
**Unsigned** here.

## Summary table

| Format | Mechanism | Cryptographically meaningful? |
|---|---|---|
| `.msi` | `WinVerifyTrust` on the file | Yes, except that revocation is not checked |
| `.nupkg` | Signature keys in `build-info.yaml` | No |
| `.pkg` | Signature keys in `build-info.yaml` | No |
| `.nupkg` (`.signature.p7s`) | Not read | Not applicable |

## Hashing

Package Inspector computes **no hashes**. There is no SHA-256 display, no hash of the
package, no per-file digest, no comparison against a published checksum, and no
comparison of any kind. The certificate hash that `-g` can print is a value copied out
of the package's own YAML, not something the tool calculates.

If a page, a script or a colleague tells you Package Inspector verified a hash, it
did not.

## What to run when you need a real answer

Do the reading in Package Inspector, then verify with the tools that actually verify.

Full Authenticode validation, including chain, revocation and timestamp:

```powershell
Get-AuthenticodeSignature .\VendorApp.msi | Format-List *
```

The `Status` field is the answer. `Valid` is the only good value; `UnknownError`,
`NotSigned`, `HashMismatch` and `NotTrusted` each mean something
different and specific. `SignerCertificate` and `TimeStamperCertificate` give you
the signer and whether the signature will survive certificate expiry.

The same check across a directory of packages:

```powershell
Get-ChildItem *.msi | ForEach-Object {
    $s = Get-AuthenticodeSignature $_.FullName
    [pscustomobject]@{ Name = $_.Name; Status = $s.Status; Signer = $s.SignerCertificate.Subject }
}
```

Verbose verification with the full chain, when you need to see why a status is bad:

```powershell
signtool verify /pa /v .\VendorApp.msi
```

NuGet package signatures:

```powershell
nuget verify -Signatures .\VendorApp.nupkg
```

A file hash to compare against a vendor's published checksum:

```powershell
Get-FileHash .\VendorApp.msi -Algorithm SHA256
```

## Reading the result together

A sensible pre-deployment check on a vendor MSI is both tools, in this order:

1. `Get-AuthenticodeSignature` — is the signature genuinely valid and trusted here?
2. `Get-FileHash` against the vendor's published SHA-256 — did you download what they
   published?
3. Package Inspector — given that it is authentic, what does it actually do?

Package Inspector answers the third question well and the second not at all. For the
first, its **Signed** badge on an MSI is a real verification of the file, but it does
not check revocation and it names no timestamp.

## Where the tool's own signature stands

The published release binaries of Package Inspector are themselves **unsigned** — the
release workflow says so in the release notes it generates. Sign them with your own
certificate before deploying to a fleet. See
[Installation](Installation#release-binaries-are-unsigned).
