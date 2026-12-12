# Common.Cents

Common.Cents is a .NET library in development for reading QIF and OFX exports into a single document of accounts, transactions, securities, prices, and balances.

## Building from source

Install the .NET 11 SDK and the .NET 8, 10, and 11 runtimes. From the repository root, run

```sh
dotnet tool restore
dotnet restore
dotnet build -c Release --no-restore
dotnet pack -c Release --no-build -o nupkgs
dotnet tool run dotnet-validate -- package local ./nupkgs/*.nupkg
```

The library lives in `src/Common.Cents` and the xUnit tests live in `tests/Common.Cents.Tests`. The build produces local packages only.

## License

[MIT](license.txt)
