# Quillwright benchmarks

We measured **Quillwright 0.3.0** on **15 December 2026**.

- [Results, environment, limitations and reproduction commands](../docs/benchmarks.md)
- [Snapshot with source and assembly hashes](../docs/benchmark-results/2026-12-15.json)
- [Raw BenchmarkDotNet reports](../docs/benchmark-results/2026-12-15/)
- [Website charts](https://wrightsuite.com/#benchmarks)

Use the [measured source `5e19f43a5100`](https://github.com/WrightDocumentSuite/quillwright/tree/5e19f43a5100c60a722bd436de8f789dbb7f757f) and the [Quillwright.Benchmarks project](Quillwright.Benchmarks/). Run the classes sequentially with the commands in the report.

We ran BenchmarkDotNet 0.15.8 with .NET SDK 10.0.404 and runtime 10.0.15 on a shared 12th Gen Intel Core i3-12100F with Ubuntu 24.04.4 LTS. The November run used a Windows server with a Xeon Gold 5412U. Compare methods on the same host and workload.
