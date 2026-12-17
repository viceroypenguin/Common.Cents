# Common.Cents

Common.Cents is a .NET library in development for reading bank, credit card, investment and ledger exports into a single document of accounts, transactions, securities, prices, and balances. It accepts QIF, OFX (including QFX and QBO), bank and Peachtree journal CSV, ISO 20022 CAMT, SWIFT MT940 and MT942, BAI2, and IIF.

## Reading an export

```csharp
using Common.Cents;

var options = new FinancialReadOptions
{
    QifOptions = new() { DateOrder = QifDateOrder.MonthDayYear },
};
FinancialDocument document = await FinancialFile.ReadAsync(stream, options, cancellationToken);
foreach (var issue in document.Diagnostics)
    Console.WriteLine($"Line {issue.Line} ({issue.Severity}, {issue.Code}) {issue.Message}");
```

The path overload accepts the same options. The stream overload reads from the current position and leaves the stream open. Cancellation, invalid arguments, and I/O errors propagate to the caller. Check `IsPartial` before using the result. Diagnostics contain a severity, a stable code, and a one-based source line.

The document and its entries are records with named `init` properties. Use an object initializer when creating one in application code.

```csharp
var payment = new FinancialTransaction
{
    Date = new DateOnly(2025, 2, 1),
    Details = new CashMovement { Amount = -12.50m, Currency = "USD", Payee = "Market" },
};
```

Keys connect related records within a document. Transactions and balances can have a null account key when the export omits the account. Source transaction IDs are scoped to their account. Cash flows and changes in shares are signed. Each reported transfer remains separate so consumers can reconcile both sides. Consumers also decide how to post entries and adjust lots for a stock split.

## QIF

The reader follows account and section changes in Quicken-style and Microsoft Money exports. It reads banking, credit card, cash, asset and liability records, split allocations, account balances, categories, securities and quoted prices. A bank export without an account keeps a null account key. Bracketed transfer destinations keep their names even if the account is absent.

- The default date order accepts unambiguous dates. For `03/04/24` it reports `AmbiguousDate` and skips the record. Set `QifOptions.DateOrder` to `MonthDayYear`, `DayMonthYear`, or `YearMonthDay` and read again. Two-digit years use 1950–2049, with apostrophe years in the 2000s.
- The default number format is `1,234.56`. Set `QifOptions.NumberFormat` to `QifNumberFormat.DecimalComma` for `1.234,56`. Use `Encoding` to override UTF-8 for older exports. A byte order mark takes precedence.
- Investment events include purchases, sales, distributions, reinvestments, cash and share transfers, and stock splits. For Quicken's `NStkSplit`, `Q20` gives a ratio of 2 and `Q5` gives 0.5.
- A `T` account type with payload `01` (hex) and a `!Type:` header with payload `FB FF FF FF` are accepted as `Oth L`. Each produces a `NonstandardQifAccountType` warning.
- Adjacent amount-less `Buy` and `Sell` records in one investment section are skipped when their dates and share quantities match and their memos mark opposite sides of a name change between two security names.
- A share addition with a memo reporting zero shares and a missing or zero quantity produces a `QifZeroShareAddition` warning. A price row with an empty price field produces a `MissingQifPrice` warning. The reader skips both kinds of record.
- Unsupported actions, class and memorized-transaction sections, and malformed records produce diagnostics. Valid records remain available.

## OFX

Common.Cents accepts OFX 1.x SGML with an `OFXHEADER` and OFX 2.x XML. It reads bank, credit card and investment statements. The reader keeps the calendar date at the source, uses the statement or transaction currency when supplied, and preserves each account's `FITID` values. It reads ledger and available balances, investment cash, security information, and dated prices.

A failed OFX response does not contribute transactions. The reader skips correction instructions with `UnsupportedTransactionType` because they refer to earlier imports. Transactions missing a `FITID` retain a null source ID and a diagnostic.

Investment statements can contain cash transactions, buys, sells, income, reinvestments, returns of capital, transfers of shares, and splits. A split preserves the reported numerator, denominator, old and new units, and fractional cash when supplied. Other actions produce `UnsupportedInvestmentAction`.

The decoder buffers the OFX document, prohibits XML DTDs, and handles omitted SGML value end tags. It recognizes UTF-8, Windows-1252 and Latin-1 headers. A structurally invalid document can prevent recovery. Invalid values in an otherwise readable statement produce diagnostics without discarding other valid transactions.

### Quicken and QuickBooks Web Connect

OFX-based `.qfx` and `.qbo` files use the same reader. Both paths and streams report `FinancialFormat.Ofx` because the data can be identical. The reader accepts Intuit metadata, compact headers and trailing NULs. A statement with a missing account or empty account ID gets its own document-local account, a null `SourceId` and a diagnostic. Resolve it before importing.

## CSV bank and card exports

The first nonblank line must be a header. The reader recognizes comma, semicolon and tab delimiters, quoted fields, embedded newlines, escaped quotes and parentheses for negative amounts.

- Supply `Date` (or a posting, booking or transaction date), plus a signed `Amount` or separate `Debit` and `Credit` columns. Withdrawals, deposits, outflows and inflows are recognized as equivalents. Debits may be signed or unsigned. Negative credits, simultaneous nonzero debits and credits, and amounts that conflict with the debit or credit produce diagnostics.
- Optional columns include `Account`, `Transaction ID`, `Payee` or `Description`, `Memo`, `Number`, `Category`, `Currency` and `Balance`. The reader also recognizes `IBAN`, `Ref`, `Num` and `CCY`. Running balances without an account have a null account key.
- A row labeled `Opening Balance` in the description with a balance, no transaction ID and a blank or zero amount contributes only an opening balance.
- Set `CsvOptions.DateOrder` and `CsvOptions.NumberFormat` for CSV field conventions. Use `Encoding` for text encoding. By default, use ISO dates such as `2025-03-04` to avoid ambiguity. Values must be numeric, without currency symbols.

## ISO 20022 bank statements

The XML reader accepts bank-to-customer account reports (`camt.052`), statements (`camt.053`) and debit/credit notifications (`camt.054`). It uses the booking date when present, otherwise the value date. Credit and debit indicators determine signs. A reversal keeps its reported direction. Check `IsReversal` and `ClearingStatus.Pending` before posting.

The reader skips informational entries with a diagnostic and marks future entries as pending. An explicit counterparty IBAN links to a local account only when the match is unique. Each reported side remains separate.

One bank entry becomes one cash movement. When a batch includes several transaction details, the reader emits allocations only if their currencies and amounts reconcile with the entry. Otherwise the entry stays intact with a diagnostic. The reader recognizes opening, closing, prior closing, interim and available balances.

## SWIFT MT940 and MT942

The reader recognizes tagged MT940 statements and MT942 intraday reports, including FIN envelopes. It uses the value date in field 61 and the currency from the balance, floor limit or intraday summary. Other FIN message types produce an `UnsupportedFormat` diagnostic. It keeps the account owner reference in `Number`, the bank reference in `SourceTransactionId`, and continuation lines and field 86 in `Memo`. A reversed credit is negative and a reversed debit is positive. Dates use the 1950–2049 window.

Opening, closing and available balances are reported independently of transaction amounts. The reader leaves bank-specific structured narrative codes intact.

## BAI2 cash management reports

The BAI2 reader accepts line-oriented version 2 update groups. It follows account changes, reads monetary detail records and continuation text, and captures opening, closing, current and available balances. Summary totals do not create transactions. The reader uses the group as-of date unless a detail carries a value date. Dates use the 1950–2049 window.

The reader applies the currency’s minor unit and derives the sign from the detail type code. It uses the account currency, then the group currency, then the BAI default of USD. Unsupported or bank-specific detail codes produce a diagnostic. The bank and customer references map to `SourceTransactionId` and `Number`.

Control totals use the original unscaled amounts. Check `IsPartial` before import. A blank account trailer total is accepted for a zero balance of source amounts. Group and file trailer amounts are required. A `ControlTotalMismatch` diagnostic identifies the account, group or file trailer whose expected amount or record count differs.

## QuickBooks Desktop IIF

The reader accepts tab-delimited `!ACCNT` declarations and `TRNS`, `SPL`, and `ENDTRNS` transaction groups. It follows the column headers for each record type. Dates use month-first or ISO order and amounts use a decimal point. Use `Encoding` for older exports.

Each complete, balanced group becomes a `JournalEntry`. Its postings identify ledger accounts through document-local keys and preserve source order, with positive debits and negative credits. The entry retains the source transaction type, ID, number and memo when supplied. Unsupported lists, malformed entries, and mismatched posting totals produce diagnostics.

## Peachtree and Sage 50 U.S. journal CSV

The reader recognizes General Journal, Cash Receipts Journal, and Cash Disbursements Journal exports with column headings and explicit G/L accounts. It groups consecutive rows using their repeated entry fields and `Number of Distributions`. Dates use month-first or ISO order and amounts use a decimal point.

Each balanced group becomes a `JournalEntry`. Its postings use the source G/L account identifiers and preserve the order of distributions. Cash journals include the reported cash posting and any discounts with a supplied discount account. Include all distributions and their account identifiers when exporting. For example, an invoice payment whose distribution omits the original receivable or payable account produces a diagnostic.

## Building from source

Install the .NET 11 SDK and the .NET 8, 10, and 11 runtimes. From the repository root, run

```sh
dotnet tool restore
dotnet restore
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
dotnet pack -c Release --no-build -o nupkgs
for package in ./nupkgs/*.nupkg
do
    dotnet tool run dotnet-validate -- package local "$package"
done
```

The library lives in `src/Common.Cents` and the xUnit tests live in `tests/Common.Cents.Tests`. The build produces local packages only.

## License

[MIT](license.txt) covers the library. The [third-party test examples](tests/Common.Cents.Tests/Examples/README.md) retain their upstream licenses and are excluded from the package.
