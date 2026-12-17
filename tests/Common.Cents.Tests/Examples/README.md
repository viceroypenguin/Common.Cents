# Test examples

## Synthetic examples

[`synthetic/quicken-corner-cases.qif`](synthetic/quicken-corner-cases.qif) uses made-up records to exercise four Quicken export cases. It contains the legacy `Oth L` payloads `01` in an account type and `FB FF FF FF` in a section header, an adjacent security name-change pair, a share addition with a zero-share memo, and a blank price row. The legacy payloads are literal bytes. This example is covered by the repository's MIT license.

## Upstream examples

The test suite reads these exports from disk through the public path and stream overloads. No download is needed during a build or test run. Each file retains its original name, bytes, line endings and encoding. The source links pin the revision used for the tests.

The files in each directory are distributed separately under the corresponding upstream terms. The license and notice files are included alongside the data. None of these files ship in the Common.Cents NuGet package.

| Directory | Source at the tested revision | Original directories |
|---|---|---|
| `gnucash` | [Gnucash/gnucash · `19c6b0bd09`](https://github.com/Gnucash/gnucash/tree/19c6b0bd09e5e10c88dfbc3a6b065fd696270a31) | [`doc/examples`](https://github.com/Gnucash/gnucash/tree/19c6b0bd09e5e10c88dfbc3a6b065fd696270a31/doc/examples) |
| `BankingTools` | [jim-dale/BankingTools · `4bff569b80`](https://github.com/jim-dale/BankingTools/tree/4bff569b8087ef03046d2053ef3e5015d5c5005b) | [`test/OfxNet.IntegrationTests`](https://github.com/jim-dale/BankingTools/tree/4bff569b8087ef03046d2053ef3e5015d5c5005b/test/OfxNet.IntegrationTests) |
