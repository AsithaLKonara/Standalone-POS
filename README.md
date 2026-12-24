# XONIT Retail POS

Lightweight, offline-first standalone supermarket POS designed for older Windows computers (4 GB RAM, Core i3 2nd Gen, HDD supported), with a lifetime license model and a layered architecture ready for future multi-terminal LAN expansion.

## Core Documents

- [PROJECT_SPECIFICATION.md](Docs/PROJECT_SPECIFICATION.md) — Product requirements, scope, and v1 boundaries.
- [TECHNICAL_ARCHITECTURE.md](Docs/TECHNICAL_ARCHITECTURE.md) — Architecture, database rules, interfaces, and UI standards.
- [DEVELOPMENT_ROADMAP.md](Docs/DEVELOPMENT_ROADMAP.md) — Milestones, task breakdown, and acceptance criteria.
- [Plan.md](Docs/Plan.md) — Original full technical specification & development plan.

## Solution Structure

```text
XONIT.RetailPOS/
├── XONIT.RetailPOS.sln
├── src/
│   ├── RetailPOS.Core/            # Entities, DTOs, Interfaces, Enums, Exceptions
│   ├── RetailPOS.Application/     # Services, Validators, UseCases, Mappings
│   ├── RetailPOS.Infrastructure/  # SQLite, Dapper repositories, Hardware, Security, Backup, Updates
│   ├── RetailPOS.Desktop/         # WinForms UI (light theme, keyboard-first POS)
│   ├── RetailPOS.Updater/         # Standalone signed release updater
│   └── RetailPOS.Tests/           # Unit, Integration, and Performance tests (xUnit)
├── database/
│   └── migrations/                # Version-controlled SQLite SQL migrations
├── installer/                     # Inno Setup installer scripts
└── Docs/                          # Specifications and architecture docs
```

## Runtime Data Layout (Windows)

Production data is never stored in `Program Files`. All runtime files live under:

```text
C:\ProgramData\XONIT\RetailPOS\
├── Database\retailpos.db
├── Backups\
│   ├── daily\
│   └── manual\
├── Logs\
├── Config\
└── Updates\
```

## Status

**XONIT 5.0.0** implementation complete (Migrations `001`–`019`, all **15 sidebar modules** live including IRD 2026 VAT/Tax Invoice compliance calculator & monthly serial generator, tamper-evident hash-chained Electronic Journal, X/Z-Reports, RAMIS-ready JSON exporter, AES-256-GCM encrypted backups & restore verification, SQLite FTS5 search, multi-unit conversions & bundles, MT-SICS/CAS/Digi scale parser, live POS promotion & coupon evaluation, manager approval escalation, cash drawer auto-kick, dual-screen customer display, Unicode Sinhala/Tamil printing, HTML print-ready reports, dry-run CSV bulk import, single-instance Mutex & `--kiosk` mode). Physical legacy Windows hardware and LAN server deployment remain external QA/infrastructure phases. See [XONIT_V5_ENTERPRISE_MARKET_REPORT_AND_PLAN.md](Docs/XONIT_V5_ENTERPRISE_MARKET_REPORT_AND_PLAN.md), [XONIT_V4_LAN_ARCHITECTURE.md](Docs/XONIT_V4_LAN_ARCHITECTURE.md), and [QA_RELEASE_CHECKLIST.md](Docs/QA_RELEASE_CHECKLIST.md).
