# OCRTools Product Direction And Execution Plan

## 1. Document Purpose

This document is the concrete execution brief for repositioning OCRTools.

It is written for:

- product planning
- homepage redesign
- Microsoft Store copy updates
- implementation handoff to Cursor / Kiro

The goal is to move OCRTools away from a generic "toolbox" impression and toward a clear, competitive product identity.

---

## 2. Product Positioning

### 2.1 One-sentence positioning

OCRTools is a local-first Chinese document processing workspace for turning invoices, receipts, scanned files, and image PDFs into searchable, exportable, archivable results.

### 2.2 What OCRTools is not

OCRTools is not trying to become:

- a full office suite
- a general PDF mega-tool
- a random collection of AI demos
- a broad image utility platform

### 2.3 What OCRTools should become

OCRTools should become:

**A practical desktop workflow tool for batch document digitization and structured extraction in Chinese office scenarios.**

### 2.4 Primary user groups

- small business finance staff
- admin / back-office staff
- reimbursement document organizers
- merchants handling receipts and invoices
- users archiving scanned documents locally

### 2.5 Core value proposition

Users should choose OCRTools because it helps them:

- process batches instead of one file at a time
- work offline and keep files local
- extract useful structured results instead of only raw text
- reopen, review, and archive work later

---

## 3. Strategic Product Direction

## 3.1 Main direction

Build OCRTools around this core theme:

**Batch processing of invoices, receipts, scanned documents, and searchable archives**

### 3.2 Two core product pillars

#### Pillar A: Structured document extraction

Main examples:

- invoice batch recognition
- receipt / reimbursement form extraction
- export to Excel / CSV / JSON
- review low-confidence fields

#### Pillar B: Scanned archive digitization

Main examples:

- scanned PDF to searchable PDF
- image PDF to searchable archive
- OCR history and reopen workflow
- batch processing and organized outputs

### 3.3 Secondary tools

These tools remain useful but should not define the product:

- PDF merge
- PDF split
- PDF compress
- PDF to image
- image to PDF
- background removal

They should be presented as supporting utilities, not the main identity.

---

## 4. Homepage Redesign Goal

## 4.1 Current problem

The current homepage behaves like a tool grid:

- all tools look equal
- the product appears broad but shallow
- users do not immediately understand the main use cases

### 4.2 New homepage goal

Within 5 seconds, users should understand:

1. this software is for document processing
2. its strongest scenarios are invoices and scanned files
3. it supports batch work, export, and history

### 4.3 Homepage design principle

The homepage should shift from:

**tool list**

to:

**scenario workspace**

---

## 5. New Homepage Information Architecture

## 5.1 Page structure overview

The homepage should be rebuilt in this order:

1. hero / primary task area
2. core scenarios section
3. recent tasks section
4. supporting tools section
5. model / engine status section

---

## 5.2 Hero area

### Purpose

Immediately explain what OCRTools is for and give users 2-3 strong entry points.

### Recommended content

#### Title

`票据与扫描件处理`

#### Subtitle

`批量识别发票和扫描件，导出 Excel，生成可搜索 PDF，并保留处理记录。`

#### Primary buttons

- `识别票据`
- `处理扫描件`
- `查看历史`

### Optional helper text

`本地离线处理，适合财务、行政和日常归档场景。`

### Layout recommendation

- left side: title, subtitle, action buttons
- right side: a compact "today's workflow" panel or recent task preview

Do not use the old equal-weight card wall at the top.

---

## 5.3 Core scenarios section

### Purpose

Show the 3 most important user journeys.

### Section title

`常用场景`

### Three primary scenario cards

#### Card 1

**Title:** `票据批量识别`

**Description:**  
`导入发票、收据或报销单，按模板提取字段并导出 Excel。`

**Primary action:** `开始识别`

**Secondary hint:** `适合财务报销、票据整理、批量录入`

#### Card 2

**Title:** `扫描件转可搜索 PDF`

**Description:**  
`将扫描 PDF 或图片 PDF 转换为可搜索、可复制文本的归档文件。`

**Primary action:** `开始处理`

**Secondary hint:** `适合档案整理、历史资料电子化`

#### Card 3

**Title:** `图片文字提取`

**Description:**  
`从截图、照片或扫描图中提取文字，支持批量 OCR 和结果导出。`

**Primary action:** `提取文字`

**Secondary hint:** `适合截图识别、纸质资料转文本`

### Layout recommendation

- use 3 large cards
- these cards should be visually stronger than the supporting tools
- these are the homepage's most important clickable surfaces

---

## 5.4 Recent tasks section

### Purpose

Reinforce that OCRTools is a workflow product, not a one-off utility.

### Section title

`最近处理`

### Show

- last batch OCR task
- last invoice batch export
- last searchable PDF conversion

### Each row should show

- task name
- task type
- processed time
- success count / file count
- quick action: `重新打开`

### Empty state text

`这里会显示你最近处理过的票据、扫描件和 OCR 任务。`

---

## 5.5 Supporting tools section

### Purpose

Keep useful utilities available without letting them define the product.

### Section title

`辅助工具`

### Tools to place here

- PDF 合并
- PDF 拆分
- PDF 压缩
- PDF 转图片
- 图片转 PDF
- 批量抠图

### UI recommendation

- smaller cards or condensed list
- less visual emphasis than core scenarios
- no need to show these above the fold on smaller window sizes

---

## 5.6 Model / engine section

### Purpose

Make engine/model state useful but not dominant.

### Section title

`识别引擎与模型`

### Content

- OCR engine status
- installed model count
- storage path summary
- button: `打开模型管理`

### Important note

Do not use labels like:

- `AI Demo`
- `大模型对话测试`

on the main homepage path.

If LLM features remain, they should be hidden behind a secondary experience until they become workflow-relevant.

---

## 6. Navigation Changes

## 6.1 Navigation principles

Navigation labels should reflect user goals, not internal implementation.

### Recommended top-level nav

- `首页`
- `处理记录`
- `模型与引擎`
- `设置`

### Avoid

- `AI`
- `Demo`
- `Chat Test`
- vague technical labels

---

## 7. Tool Grouping Strategy

## 7.1 Group tools into 3 levels

### Level 1: flagship scenarios

- invoice batch recognition
- searchable PDF conversion
- image / batch OCR

### Level 2: workflow support

- history
- model management
- OCR engine setup

### Level 3: utility tools

- merge / split / compress / convert
- bg removal

### Rule

Homepage first screen should mostly show Level 1.

---

## 8. Concrete Copy Recommendations

## 8.1 Product short description

`本地离线处理票据、扫描件和图片 PDF，支持批量识别、Excel 导出、可搜索 PDF 与历史归档。`

## 8.2 Product long description

`OCRTools 面向中文办公场景，帮助用户将发票、收据、报销单、扫描件和图片 PDF 批量转换为可检索、可导出、可归档的结果。`

`它适合财务、行政、报销整理和档案数字化场景，强调本地离线处理、批量效率和历史可追溯能力。`

## 8.3 Homepage hero copy

### Version A

**Title:** `票据与扫描件处理`

**Subtitle:** `批量识别发票和扫描件，导出 Excel，生成可搜索 PDF，并保留处理记录。`

### Version B

**Title:** `把纸质资料变成可用结果`

**Subtitle:** `适合票据整理、扫描归档和图片文字提取的本地离线工作台。`

Use Version A first because it is more explicit.

---

## 9. Three-Month Execution Roadmap

## Month 1: Reposition the product

### Goal

Make users understand the product within one homepage visit.

### Tasks

1. rebuild homepage structure around scenarios
2. reduce first-screen tool count
3. add recent tasks module
4. rename navigation labels
5. rewrite Microsoft Store copy
6. reduce visibility of experimental AI messaging

### Deliverables

- redesigned homepage
- updated section hierarchy
- updated copy for homepage and store

### Acceptance criteria

- homepage first screen emphasizes 3 main scenarios
- utility tools are visually secondary
- history entry is easy to discover
- wording no longer reads like a generic toolbox

---

## Month 2: Strengthen invoice / receipt workflows

### Goal

Turn invoice batch recognition into the flagship workflow.

### Tasks

1. improve template management
2. support template duplication
3. support template import/export
4. add review flow for low-confidence fields
5. improve export options: Excel / CSV / JSON
6. add at least 2 more document types

### Recommended next document types

- 收据
- 报销单
- 银行回单 or 快递面单

### Deliverables

- stronger template workflow
- reviewable extraction results
- broader export support

### Acceptance criteria

- user can complete import -> recognize -> review -> export in one clear flow
- low-confidence fields are visible and editable
- templates feel reusable, not temporary

---

## Month 3: Strengthen scanned archive workflows

### Goal

Make searchable PDF + history a second major growth path.

### Tasks

1. improve searchable PDF batch processing feedback
2. improve output naming and output location flow
3. strengthen history search and reopen
4. add archive-oriented metadata display
5. add post-task actions:
   - open output folder
   - reopen task
   - continue next batch

### Deliverables

- smoother searchable PDF workflow
- stronger archive and reopen capability

### Acceptance criteria

- users can process multiple scanned PDFs without confusion
- output files are easy to find and understand
- history feels like a working archive, not just logs

---

## 10. Explicit "Do Not Do Now" List

To stay focused, avoid expanding these areas during the next 3 months unless directly required by the main direction:

- more random PDF utilities
- chat-first AI features
- homepage emphasis on image matting
- broad office-suite positioning
- experimental features with weak workflow connection

---

## 11. Implementation Task Breakdown For Cursor / Kiro

Use this section as a handoff checklist.

## Phase 1: Homepage restructure

### Task 1

Audit current homepage and identify:

- current card order
- current primary actions
- which tools belong to primary scenarios
- which tools should move to supporting tools

### Task 2

Redesign homepage sections into:

1. hero section
2. core scenarios
3. recent tasks
4. supporting tools
5. engine/model summary

### Task 3

Update homepage copy to use:

- scenario language
- workflow language
- document-processing language

Avoid generic "tools" wording whenever possible.

### Task 4

Adjust card emphasis:

- large cards for primary scenarios
- smaller cards/list items for supporting tools

### Task 5

Add a recent tasks component using existing history data.

---

## Phase 2: Navigation and naming cleanup

### Task 6

Rename navigation labels to:

- 首页
- 处理记录
- 模型与引擎
- 设置

### Task 7

Reduce visibility of:

- AI demo naming
- chat test naming
- technical internal phrasing

---

## Phase 3: Invoice workflow strengthening

### Task 8

Review current invoice batch page and identify:

- template creation friction
- review friction
- export friction

### Task 9

Design and implement:

- low-confidence field highlighting
- review queue or review state
- easier export choices

### Task 10

Add template lifecycle improvements:

- duplicate
- import
- export
- clearer naming

---

## Phase 4: Searchable archive workflow strengthening

### Task 11

Improve searchable PDF page UX:

- clearer batch progress
- better empty state
- clearer output destination
- stronger completion feedback

### Task 12

Add output follow-up actions:

- open output folder
- copy output path
- reopen task if supported

---

## 12. UI Acceptance Checklist

Before considering the redesign complete, confirm:

- the homepage first screen communicates product purpose clearly
- invoice processing is visually treated as a flagship workflow
- searchable PDF conversion is visually treated as a flagship workflow
- supporting tools no longer dominate the homepage
- recent task history is visible and useful
- model management appears supportive, not central
- product wording reflects a document workflow product, not a random toolbox

---

## 13. Recommended First Build Order

If development time is limited, do the work in this order:

1. homepage information architecture
2. homepage copy rewrite
3. recent tasks module
4. navigation renaming
5. invoice workflow review UI
6. searchable PDF workflow polish
7. store listing rewrite

---

## 14. Final North Star

OCRTools should aim to become:

**The best local-first Windows workspace for Chinese invoice handling and scanned document digitization.**

That is narrow enough to be memorable and broad enough to grow.
