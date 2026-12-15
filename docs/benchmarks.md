# Benchmarks

On 15 December 2026 we measured **Quillwright 0.3.0** at [release tag `v0.3.0`](https://github.com/WrightDocumentSuite/quillwright/tree/5e19f43a5100c60a722bd436de8f789dbb7f757f) (commit `5e19f43a5100c60a722bd436de8f789dbb7f757f`).

The shared machine ran Ubuntu 24.04.4 LTS (kernel 6.8.0-142-generic) on a 12th Gen Intel Core i3-12100F with 4 cores, 8 threads and 31.2 GiB RAM. We used .NET SDK 10.0.404, .NET 10.0.15 (10.0.15, 10.0.1526.53008) and BenchmarkDotNet 0.15.8. Benchmark classes ran one at a time with the original warmups and iteration counts. BenchmarkDotNet reported Concurrent Server GC. The account could not raise process priority, so measurements ran at normal priority. The Linux host had DejaVu Sans, Serif and Sans Mono installed. The snapshot lists the font file hashes.

Compare methods within the same workload. The November run used a Xeon Gold 5412U with Windows Server 2025, a different runtime and different fonts. Changes between the two runs cannot be attributed to library code alone.

## Reading the tables

The tables use pass 1 throughout. Each row gives the elapsed time and managed allocation per operation. KiB and MiB are binary units. Error is the confidence margin around the mean reported by BenchmarkDotNet. N counts retained iterations. CV is the standard deviation divided by the mean. A large margin or a high CV limits the precision of comparisons.

In the first pass, 0 of 11 rows had CV above 20%.

The [snapshot](benchmark-results/2026-12-15.json) includes the source commit, assembly hashes and every row. The [raw reports](benchmark-results/2026-12-15/) include individual iterations and GC counters.

## Measured assemblies

| Assembly | Product version |
| --- | --- |
| `BenchmarkDotNet.Annotations.dll` | `0.15.8+1e8238ef6c08e18821edae83ac8d6b0a2bb1bb98` |
| `BenchmarkDotNet.dll` | `0.15.8+1e8238ef6c08e18821edae83ac8d6b0a2bb1bb98` |
| `DocumentFormat.OpenXml.Framework.dll` | `3.5.1+Branch.main.Sha.3139fdfd27414548a41555f7848d5728f6e71a42.3139fdfd27414548a41555f7848d5728f6e71a42` |
| `DocumentFormat.OpenXml.dll` | `3.5.1+Branch.main.Sha.3139fdfd27414548a41555f7848d5728f6e71a42.3139fdfd27414548a41555f7848d5728f6e71a42` |
| `Inkwright.dll` | `0.2.0+9533264f8a737a936986b4986b4670b4c4df90d7` |
| `Quillwright.Benchmarks.dll` | `0.3.0+5e19f43a5100c60a722bd436de8f789dbb7f757f` |
| `Quillwright.Doc.dll` | `0.3.0+5e19f43a5100c60a722bd436de8f789dbb7f757f` |
| `Quillwright.Pdf.dll` | `0.3.0+5e19f43a5100c60a722bd436de8f789dbb7f757f` |
| `Quillwright.dll` | `0.3.0+5e19f43a5100c60a722bd436de8f789dbb7f757f` |

## Unavailable allocations

The exporter reported zero bytes for the rows below despite observed garbage collections. We excluded those allocation values from comparisons and retained the timings and raw counters.

| Method | Parameters | Pass | Gen 0 | Gen 1 | Gen 2 |
| --- | --- | ---: | ---: | ---: | ---: |
| ReadingBenchmarks.QuillwrightModel | Paragraphs=20000 | 1 | 43 | 21 | 9 |
| ReadingBenchmarks.QuillwrightStreaming | Paragraphs=20000 | 1 | 214 | 2 | 1 |

## Workloads

The DOCX jobs use 20,000 paragraphs. The streaming reader extracts text while the model and Open XML SDK jobs load a document and count paragraphs. PDF conversion uses separate inputs for prose and tables.

## GenerationBenchmarks

| Method | Parameters | Mean | Error | Median | Allocated | N | CV |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| QuillwrightStreaming | Paragraphs=20000 | 9.581 ms | 434.605 µs | 9.600 ms | 17.824 MiB | 9 | 2.7% |
| QuillwrightModel | Paragraphs=20000 | 16.022 ms | 1.106 ms | 15.852 ms | 18.329 MiB | 8 | 3.6% |
| OpenXmlSdk | Paragraphs=20000 | 19.674 ms | 723.342 µs | 19.473 ms | 18.721 MiB | 10 | 2.4% |

## LegacyBenchmarks

| Method | Parameters | Mean | Error | Median | Allocated | N | CV |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Write | Paragraphs=20000 | 24.443 ms | 2.894 ms | 24.828 ms | 48.279 MiB | 10 | 7.8% |
| Read | Paragraphs=20000 | 37.590 ms | 10.115 ms | 36.475 ms | 51.298 MiB | 10 | 17.8% |

## PdfBenchmarks

| Method | Parameters | Mean | Error | Median | Allocated | N | CV |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Prose | Paragraphs=2000 | 83.565 ms | 5.515 ms | 82.052 ms | 111.221 MiB | 10 | 4.4% |
| Tagged | Paragraphs=2000 | 91.474 ms | 17.178 ms | 87.000 ms | 121.762 MiB | 10 | 12.4% |
| Tabular | Paragraphs=2000 | 38.248 ms | 5.612 ms | 39.887 ms | 62.387 MiB | 9 | 8.7% |

## ReadingBenchmarks

| Method | Parameters | Mean | Error | Median | Allocated | N | CV |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| QuillwrightModel | Paragraphs=20000 | 19.723 ms | 209.257 µs | 19.740 ms | unavailable | 9 | 0.6% |
| QuillwrightStreaming | Paragraphs=20000 | 14.225 ms | 223.155 µs | 14.197 ms | unavailable | 10 | 1.0% |
| OpenXmlSdk | Paragraphs=20000 | 29.940 ms | 616.685 µs | 29.911 ms | 15.773 MiB | 8 | 1.1% |

## Reproduce

Use a clean standalone public checkout at the source commit above, the pinned SDK, and the required fonts. Run each class in a separate process with a distinct artifact directory. This avoids shared generated-build cleanup between benchmark sessions.

```sh
dotnet restore benchmarks/Quillwright.Benchmarks/Quillwright.Benchmarks.csproj --locked-mode
dotnet build benchmarks/Quillwright.Benchmarks/Quillwright.Benchmarks.csproj -c Release --no-restore
dotnet run -c Release --project benchmarks/Quillwright.Benchmarks/Quillwright.Benchmarks.csproj --no-build -- --filter "Quillwright.Benchmarks.GenerationBenchmarks.*" --exporters json --artifacts "BenchmarkDotNet.Artifacts/GenerationBenchmarks"
dotnet run -c Release --project benchmarks/Quillwright.Benchmarks/Quillwright.Benchmarks.csproj --no-build -- --filter "Quillwright.Benchmarks.LegacyBenchmarks.*" --exporters json --artifacts "BenchmarkDotNet.Artifacts/LegacyBenchmarks"
dotnet run -c Release --project benchmarks/Quillwright.Benchmarks/Quillwright.Benchmarks.csproj --no-build -- --filter "Quillwright.Benchmarks.PdfBenchmarks.*" --exporters json --artifacts "BenchmarkDotNet.Artifacts/PdfBenchmarks"
dotnet run -c Release --project benchmarks/Quillwright.Benchmarks/Quillwright.Benchmarks.csproj --no-build -- --filter "Quillwright.Benchmarks.ReadingBenchmarks.*" --exporters json --artifacts "BenchmarkDotNet.Artifacts/ReadingBenchmarks"
```

For a new comparison, rerun the complete suite and retain the environment and raw reports.

## Earlier measurements

The [9 November report](https://github.com/WrightDocumentSuite/quillwright/blob/5e19f43a5100c60a722bd436de8f789dbb7f757f/docs/benchmarks.md) and [November snapshot](benchmark-results/2026-11-09.json) preserve the earlier hardware, versions and measurements.
