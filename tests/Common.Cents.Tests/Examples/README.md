# Test examples

## Synthetic examples

[`synthetic/quicken-corner-cases.qif`](synthetic/quicken-corner-cases.qif) uses made-up records to exercise four Quicken export cases. It contains the legacy `Oth L` payloads `01` in an account type and `FB FF FF FF` in a section header, an adjacent security name-change pair, a share addition with a zero-share memo, and a blank price row. The legacy payloads are literal bytes. This example is covered by the repository's MIT license.

## Upstream examples

The test suite reads these exports from disk through the public path and stream overloads. No download is needed during a build or test run. Each file retains its original name, bytes, line endings and encoding. The source links pin the revision used for the tests.

The files in each directory are distributed separately under the corresponding upstream terms. The license and notice files are included alongside the data. None of these files ship in the Common.Cents NuGet package.

| Directory | Source at the tested revision | Original directories |
|---|---|---|
| `actual` | [actualbudget/actual · `d008ef94cf`](https://github.com/actualbudget/actual/tree/d008ef94cf275a96b6bcab13a697a1fbf167a8f9) | [`packages/loot-core/src/mocks/files`](https://github.com/actualbudget/actual/tree/d008ef94cf275a96b6bcab13a697a1fbf167a8f9/packages/loot-core/src/mocks/files) |
| `tidyimport-samples` | [ArachnAI/tidyimport-samples · `f05e625f3d`](https://github.com/ArachnAI/tidyimport-samples/tree/f05e625f3d28e5f0b79ca9511755644da1fdb74f) | [`qbo`](https://github.com/ArachnAI/tidyimport-samples/tree/f05e625f3d28e5f0b79ca9511755644da1fdb74f/qbo) |
| `beangulp` | [beancount/beangulp · `81972f0e2a`](https://github.com/beancount/beangulp/tree/81972f0e2ad14f24140598cb292bedbb20fe6a83) | [`beangulp/file_type_testdata`](https://github.com/beancount/beangulp/tree/81972f0e2ad14f24140598cb292bedbb20fe6a83/beangulp/file_type_testdata) |
| `dubbl` | [dubbl-org/dubbl · `13c3cf14e7`](https://github.com/dubbl-org/dubbl/tree/13c3cf14e7900d32ad0ee8081c385e404dc120f9) | [`assets/bank-statements`](https://github.com/dubbl-org/dubbl/tree/13c3cf14e7900d32ad0ee8081c385e404dc120f9/assets/bank-statements) |
| `dirigible` | [eclipse-dirigible/dirigible · `8838d68b1e`](https://github.com/eclipse-dirigible/dirigible/tree/8838d68b1eec836bb457ec45d07bd2288cba31c4) | [`tests/tests-integrations/src/main/resources/IntentStatementImportIT`](https://github.com/eclipse-dirigible/dirigible/tree/8838d68b1eec836bb457ec45d07bd2288cba31c4/tests/tests-integrations/src/main/resources/IntentStatementImportIT) |
| `gnucash` | [Gnucash/gnucash · `19c6b0bd09`](https://github.com/Gnucash/gnucash/tree/19c6b0bd09e5e10c88dfbc3a6b065fd696270a31) | [`doc/examples`](https://github.com/Gnucash/gnucash/tree/19c6b0bd09e5e10c88dfbc3a6b065fd696270a31/doc/examples), [`gnucash/import-export/csv-imp/test`](https://github.com/Gnucash/gnucash/tree/19c6b0bd09e5e10c88dfbc3a6b065fd696270a31/gnucash/import-export/csv-imp/test) |
| `stripe-iiftoqbo` | [gtolle/stripe-iiftoqbo · `9a75fa647f`](https://github.com/gtolle/stripe-iiftoqbo/tree/9a75fa647f97dcb197888ef8a48bea8bab95a81e) | [`spec/sample-data`](https://github.com/gtolle/stripe-iiftoqbo/tree/9a75fa647f97dcb197888ef8a48bea8bab95a81e/spec/sample-data) |
| `BankingTools` | [jim-dale/BankingTools · `4bff569b80`](https://github.com/jim-dale/BankingTools/tree/4bff569b8087ef03046d2053ef3e5015d5c5005b) | [`test/OfxNet.IntegrationTests`](https://github.com/jim-dale/BankingTools/tree/4bff569b8087ef03046d2053ef3e5015d5c5005b/test/OfxNet.IntegrationTests) |
| `ofxstatement-iso20022` | [kedder/ofxstatement-iso20022 · `806c27f249`](https://github.com/kedder/ofxstatement-iso20022/tree/806c27f249b2d4c59402d28600c41e7939506b6c) | [`tests/samples`](https://github.com/kedder/ofxstatement-iso20022/tree/806c27f249b2d4c59402d28600c41e7939506b6c/tests/samples) |
| `statement-normalizer` | [Maxed-OSS/statement-normalizer · `0963c962a5`](https://github.com/Maxed-OSS/statement-normalizer/tree/0963c962a5ab618761ab57b604bad10578d39a0f) | [`examples`](https://github.com/Maxed-OSS/statement-normalizer/tree/0963c962a5ab618761ab57b604bad10578d39a0f/examples) |
| `monetr` | [monetr/monetr · `844700ce19`](https://github.com/monetr/monetr/tree/844700ce192b5a0a950f3ae7e57843e0c047a694) | [`server/datasources/ofx/fixtures`](https://github.com/monetr/monetr/tree/844700ce192b5a0a950f3ae7e57843e0c047a694/server/datasources/ofx/fixtures) |
| `Iso20022Net` | [Nivaes/Iso20022Net · `78d12efc8e`](https://github.com/Nivaes/Iso20022Net/tree/78d12efc8e1967c8b47edca0bbc89b9390601a71) | [`Iso20022.UnitTest/Resources/Camt`](https://github.com/Nivaes/Iso20022Net/tree/78d12efc8e1967c8b47edca0bbc89b9390601a71/Iso20022.UnitTest/Resources/Camt) |
| `bankstatementparser` | [sebastienrousseau/bankstatementparser · `b561f637b5`](https://github.com/sebastienrousseau/bankstatementparser/tree/b561f637b58fce9c93208696246e5ac2858da412) | [`tests/test_data`](https://github.com/sebastienrousseau/bankstatementparser/tree/b561f637b58fce9c93208696246e5ac2858da412/tests/test_data), [`tests/test_data/golden`](https://github.com/sebastienrousseau/bankstatementparser/tree/b561f637b58fce9c93208696246e5ac2858da412/tests/test_data/golden) |
| `ledgeline` | [zmre/ledgeline · `82e7669fac`](https://github.com/zmre/ledgeline/tree/82e7669face966b489c73df87fdea974cd78cf5c) | [`fixtures/import/ofx`](https://github.com/zmre/ledgeline/tree/82e7669face966b489c73df87fdea974cd78cf5c/fixtures/import/ofx) |
