# Templates

```bash
dotnet add package Quillwright.Templates
```

A template is an ordinary Word document with the places to fill marked. The model is an
ordinary C# type. An incremental source generator writes the binder that connects them, so
filling a document uses no reflection and works under Native AOT.

## The model

```csharp
using Quillwright.Templates;

[WordTemplate]
public partial record InvoiceLine(
    [property: TemplateField("Description")] string Text,
    int Quantity,
    [property: TemplateField(Format = "N2")] decimal Amount);

[WordTemplate]
public partial record Invoice
{
    public required string Customer { get; init; }

    [TemplateField("Number")]
    public required string InvoiceNumber { get; init; }

    [TemplateField(Format = "dd.MM.yyyy")]
    public DateTime Issued { get; init; }

    [TemplateRows("Lines")]
    public IReadOnlyList<InvoiceLine> Lines { get; init; } = [];

    [TemplateCondition("ShowTerms")]
    public bool HasTerms { get; init; }

    [TemplateImage(WidthCentimeters = 3)]
    public ImageData? Logo { get; init; }
}
```

The type (and any containing types if it is nested) must be `partial`. Every public property
and field takes part unless marked `[TemplateIgnore]`; the role is inferred from the type —
`bool` is a condition, `ImageData` is a picture, everything else is text — and can be stated
explicitly with an attribute.

## Generator diagnostics

To inspect the generated binders on disk, build with:

```sh
dotnet build -c Release -t:Rebuild -p:EmitCompilerGeneratedFiles=true
```

`Rebuild` ensures the compiler runs even when the project was already built: changing only the
emit flag can leave compilation up to date and produce no saved binder for that project.

The generator uses bounded file names based on a SHA-256 hash of the complete metadata name,
including the namespace, containing types, and generic arity. Long or nested model names therefore
do not exceed the filesystem's file-name limit. Identical type identities produce identical names
across builds. The SDK writes these files beneath its intermediate output directory; if setting
`CompilerGeneratedFilesOutputPath`, keep that directory outside the project's `Compile` globs
to avoid compiling saved output again on the next build.

| Code | Situation |
| --- | --- |
| `QWT001` | A `[WordTemplate]` type or one of its containing types is not `partial` |
| `QWT002` | The type shape is not supported (static, abstract, ref-like, or file-local) |
| `QWT003` | A `[TemplateRows]` member is not a sequence of `[WordTemplate]` / `ITemplateModel` items |

## Marking the template

Three conventions are supported, because documents in the wild use all three, and a template
can mix them.

| Convention | Looks like | Best for |
| --- | --- | --- |
| Placeholder | `{{Customer}}` typed into the text | quick templates |
| Content control | a control tagged `Customer` | templates that authors edit in Word |
| Merge field | a `MERGEFIELD Customer` field | documents left over from a mail merge |

A placeholder works even when Word has split it across runs, which it usually has.

**Repeated rows.** A table row whose placeholders use dot notation with a collection name repeats
once per item:

| Description | Qty | Amount |
| --- | --- | --- |
| `{{Lines.Description}}` | `{{Lines.Quantity}}` | `{{Lines.Amount}}` |

**Repeated blocks.** A block-level content control tagged `rows:Lines` repeats everything
inside it per item.

**Conditions.** A block-level content control tagged `if:ShowTerms` is kept when the condition
is true and dropped when it is false.

## Filling

Rendering a DOTX to a DOCX changes the main part to a document. File saves infer the
kind from the extension. Stream rendering produces a document by default, while ordinary
stream saves preserve the source kind. Use `SaveOptions.AsTemplate` to choose explicitly.
Keep VBA by rendering DOTM to DOCM. A macro status or template kind incompatible with
the requested extension fails before the destination is replaced. To remove VBA only,
render in memory and use `SaveSanitizedAsync` with `ContentCategories.Macros`.

Each anchor is filled once. A tag and placeholder covering the same characters with the
same name count as one value. Conflicting overlaps raise `InvalidOperationException`
before the first edit, even for an in-place render.
Within repeated rows, dotted names select the named collection. Plain names look on
the item first, then on the root model. A value containing braces stays literal.

After loading a form, edit `Tag`, `Alias` and `Id` directly on a block or inline control.
Assigning null removes a previously loaded value. Other properties, such as data bindings
and the control type, survive these edits.

```csharp
TemplateResult result = await WordTemplateEngine.RenderAsync("invoice-template.docx", invoice, "invoice.docx");

Console.WriteLine($"{result.ValuesFilled} filled, {result.RegionsRepeated} rows, {result.RegionsRemoved} removed");
foreach (string name in result.UnresolvedNames)
    Console.WriteLine($"the template asks for {name}, which the model does not have");
```

`RenderAsync` also accepts `Stream` inputs and outputs (leaving both open) as well as optional `LoadOptions` and `SaveOptions`:

```csharp
TemplateResult result = await WordTemplateEngine.RenderAsync(templateStream, invoice, outputStream);
```

To work on a document already in memory:

```csharp
WordDocument template = await WordDocument.LoadAsync(path);
WordTemplateEngine.Render(template, invoice);
```

Rendering happens in three passes, because each changes what the next one sees: repeated
regions expand first, since they create paragraphs; conditions resolve next, since removing a
region removes the anchors inside it; values fill last. Every pass works on offsets, so a
placeholder split across runs is filled without the caller ever knowing it was split, and a
placeholder inside a hyperlink keeps the hyperlink.

Placeholders the model cannot answer are left in place and listed in `UnresolvedNames`, so a
template mistake shows up as a report rather than as blank space in the output.

## Without the generator

The engine takes a binder directly, which is useful for data that is not a compile-time type:

```csharp
WordTemplateEngine.Render(document, model, myBinder);
```

`ITemplateBinder` has four lookups — text, rows, condition, image — each taking the model as
`object` and a name.
