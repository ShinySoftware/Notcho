# lib

Assemblies Notcho references that aren't on a NuGet feed.

| File | What | From |
| --- | --- | --- |
| `Shiny.Glint.Client.dll` (+ `.xml`) | Glint's client: a session per run, the app and device found on its own, errors, crashes and the breadcrumbs that led to them (logs, HTTP requests, the network, screens and actions), feedback, and usage and spans from the app's `ActivitySource`s. Needs `Microsoft.Extensions.Http` (the heads have it) and `Microsoft.Extensions.Hosting.Abstractions` (in .NET 11's shared framework). Used by `src/Libraries/Notcho.Feedback`. | `bizsites/src/Glint/Shiny.Glint.Client` |
| `Shiny.Glint.Protocol.dll` (+ `.xml`) | Glint's wire format, which the client sends. | `bizsites/src/Glint/Shiny.Glint.Protocol` |

Both built Release for net11.0 from bizsites. To update them: build
`bizsites/src/Glint/Shiny.Glint.Client/Shiny.Glint.Client.csproj -c Release -p:GenerateDocumentationFile=true` and copy
`Shiny.Glint.Client.*` and `Shiny.Glint.Protocol.*` (`.dll` and `.xml`) from its `bin/Release/net11.0` here.
