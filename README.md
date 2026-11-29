## Clean Architecture

Solution `Renmei.Backend.slnx` tách biệt hoàn toàn Backend và công cụ `Importer` với ứng dụng Mobile (.NET MAUI) để đảm bảo CI độc lập và nhanh gọn:

```text
Renmei.WebApi (Presentation: Controllers, Filters, Program.cs)
     ├──► Renmei.Application: Use Cases, Interfaces, DTOs ──► Renmei.Domain: Entities, Pure Rules
     └──► Renmei.Infrastructure: EF Core DbContext, Security, Seeding, TimeProvider ──┘
Importer (CLI Pipeline: ContentSourceLoader, KanjiImportValidator, ReportWriter)
```
