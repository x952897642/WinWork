# OCRTools Product Direction And Execution Plan

## 1. Purpose

This document defines the updated product direction for OCRTools and turns it into an execution brief for design, implementation, and store positioning.

It is intended for:

- product planning
- homepage redesign
- workflow prioritization
- Microsoft Store copy updates
- implementation handoff to Cursor / Kiro

The main goal is to move OCRTools away from a generic "toolbox" impression and toward a focused local-first document workflow product.

---

## 2. Updated Product Positioning

### 2.1 One-sentence positioning

OCRTools is a local-first document processing workspace for sensitive office files, focused on scanned document digitization, searchable PDF generation, OCR extraction, review, export, and archive continuity.

### 2.2 What OCRTools is not

OCRTools is not trying to become:

- a full office suite
- a general PDF mega-tool
- a cloud AI document platform
- a "most intelligent" structured extraction engine
- a random collection of AI demos

### 2.3 What OCRTools should become

OCRTools should become:

**A practical local desktop workflow tool for sensitive document processing, archive digitization, OCR extraction, and human-review-first office work.**

### 2.4 Primary user groups

- small business finance staff
- admin / back-office staff
- reimbursement document organizers
- users handling sensitive internal files
- users digitizing scanned records locally

### 2.5 Core value proposition

Users should choose OCRTools because it helps them:

- process files locally without uploading to the cloud
- handle batches instead of one file at a time
- convert scanned files into searchable archives
- extract text and fields, then review uncertain results
- reopen, trace, and continue past work later

---

## 3. Strategic Product Direction

### 3.1 Main direction

Build OCRTools around this core theme:

**Local-first processing of scanned files and sensitive documents, with OCR extraction, review, export, and archive continuity**

### 3.2 Two product pillars

#### Pillar A: Scanned archive digitization

This becomes the first and strongest product pillar.

Main examples:

- scanned PDF to searchable PDF
- image PDF to searchable archive
- OCR history and reopen workflow
- batch processing and organized outputs
- local archive-oriented document handling

Why this pillar comes first:

- it fits local-first value clearly
- it does not rely on cloud-level large model intelligence
- it is easier to make stable and trustworthy
- it aligns strongly with privacy and archive needs

#### Pillar B: OCR extraction plus review workflow

This becomes the second pillar.

Main examples:

- invoice batch OCR extraction
- receipt / reimbursement form OCR extraction
- template-based field extraction
- low-confidence review
- export to Excel / CSV / JSON

Important positioning rule:

Do not frame this pillar as "best automatic structured extraction."

Frame it as:

**OCR extraction + template/rule assistance + human review + export**

That makes the promise realistic and better aligned with offline strengths.

### 3.3 Secondary tools

These tools remain useful but should not define the product:

- PDF merge
- PDF split
- PDF compress
- PDF to image
- image to PDF
- background removal

They should be presented as supporting utilities, not the main product identity.

---

## 4. Homepage Redesign Goal

### 4.1 Current problem

The current homepage behaves like a tool grid:

- all tools look equal
- the product appears broad but shallow
- users do not immediately understand the main use cases
- the local-first archive value is not obvious

### 4.2 New homepage goal

Within 5 seconds, users should understand:

1. this software is for local document processing
2. its strongest scenario is scanned file digitization and searchable archiving
3. it also supports OCR extraction, review, and export
4. it preserves workflow continuity through history

### 4.3 Homepage design principle

The homepage should shift from:

**tool list**

to:

**document workflow workspace**

---

## 5. New Homepage Information Architecture

### 5.1 Page structure overview

The homepage should be rebuilt in this order:

1. hero / primary task area
2. core scenarios section
3. recent tasks section
4. supporting tools section
5. model / engine status section

### 5.2 Hero area

#### Purpose

Immediately explain what OCRTools is for and give users 2-3 strong entry points.

#### Recommended content

**Title**

`扫描件与敏感文档处理`

**Subtitle**

`批量生成可搜索 PDF，提取图片文字，并在本地完成复核、导出和处理留痕。`

**Primary buttons**

- `处理扫描件`
- `提取图片文字`
- `查看处理记录`

**Optional helper text**

`适合财务、行政、档案整理和不便上传云端的本地办公场景。`

#### Layout recommendation

- left side: title, subtitle, action buttons
- right side: a compact recent-work panel or "today's workflow" summary

Do not use the old equal-weight card wall at the top.

---

### 5.3 Core scenarios section

#### Purpose

Show the 3 most important user journeys.

#### Section title

`常用场景`

#### Three primary scenario cards

**Card 1**

Title: `扫描件转可搜索 PDF`

Description:  
`将扫描 PDF 或图片 PDF 转换为可搜索、可复制文本的归档文件。`

Primary action: `开始处理`

Secondary hint: `适合档案整理、历史资料电子化、本地归档`

**Card 2**

Title: `图片文字提取`

Description:  
`从截图、照片或扫描图中提取文字，支持单图和批量 OCR。`

Primary action: `提取文字`

Secondary hint: `适合截图识别、纸质资料转文本、日常办公录入`

**Card 3**

Title: `票据提取与复核`

Description:  
`导入发票、收据或报销单，提取字段后进行人工复核并导出结果。`

Primary action: `开始提取`

Secondary hint: `适合财务报销、票据整理、敏感资料本地处理`

#### Layout recommendation

- use 3 large cards
- Card 1 should receive the strongest emphasis
- Card 2 and Card 3 should clearly remain primary, but secondary to scanned archive digitization

---

### 5.4 Recent tasks section

#### Purpose

Reinforce that OCRTools is a workflow product, not a one-off utility.

#### Section title

`最近处理`

#### Show

- last searchable PDF conversion
- last OCR batch task
- last invoice extraction task

#### Each row should show

- task name
- task type
- processed time
- success count / file count
- quick action: `重新打开`

#### Empty state text

`这里会显示你最近处理过的扫描件、OCR 任务和票据提取记录。`

---

### 5.5 Supporting tools section

#### Purpose

Keep useful utilities available without letting them define the product.

#### Section title

`辅助工具`

#### Tools to place here

- PDF 合并
- PDF 拆分
- PDF 压缩
- PDF 转图片
- 图片转 PDF
- 批量抠图

#### UI recommendation

- smaller cards or condensed list
- less visual emphasis than core scenarios
- no need to show these above the fold on smaller window sizes

---

### 5.6 Model / engine section

#### Purpose

Make engine/model state useful but not dominant.

#### Section title

`识别引擎与模型`

#### Content

- OCR engine status
- installed model count
- storage path summary
- button: `打开模型管理`

#### Important note

Do not use labels like:

- `AI Demo`
- `大模型对话测试`

on the main homepage path.

If LLM features remain, they should be hidden behind a secondary experience until they become workflow-relevant.

---

## 6. Navigation Changes

### 6.1 Navigation principles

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

### 7.1 Group tools into 3 levels

**Level 1: flagship scenarios**

- searchable PDF conversion
- image / batch OCR
- invoice / receipt OCR extraction with review

**Level 2: workflow support**

- history
- model management
- OCR engine setup

**Level 3: utility tools**

- merge / split / compress / convert
- background removal

### Rule

Homepage first screen should mostly show Level 1.

But within Level 1, emphasize:

1. searchable PDF / scanned archive work
2. OCR extraction and review

---

## 8. Concrete Copy Recommendations

### 8.1 Product short description

`本地离线处理扫描件和敏感文档，支持可搜索 PDF、图片 OCR、票据提取复核与处理记录留痕。`

### 8.2 Product long description

`OCRTools 面向中文办公场景，帮助用户将扫描件、图片 PDF 和敏感资料批量转换为可检索、可导出、可追溯的结果。`

`它适合财务、行政、档案整理和不便上传云端的办公环境，强调本地离线处理、批量效率、人工复核与历史可追溯能力。`

### 8.3 Homepage hero copy

**Version A**

Title: `扫描件与敏感文档处理`

Subtitle: `批量生成可搜索 PDF，提取图片文字，并在本地完成复核、导出和处理留痕。`

**Version B**

Title: `把本地资料变成可检索结果`

Subtitle: `适合扫描件归档、图片文字提取和敏感票据整理的本地离线工作台。`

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

- homepage first screen emphasizes scanned archive digitization first
- searchable PDF is visually treated as the strongest scenario
- supporting tools are visually secondary
- history entry is easy to discover
- wording no longer reads like a generic toolbox

---

## Month 2: Strengthen OCR extraction and review workflows

### Goal

Turn OCR extraction plus review into a practical offline workflow, not an overpromised automatic AI feature.

### Tasks

1. improve invoice/receipt template management
2. support template duplication
3. support template import/export
4. add review flow for low-confidence fields
5. improve export options: Excel / CSV / JSON
6. refine wording so the workflow is framed as extraction plus review

### Deliverables

- stronger template workflow
- reviewable extraction results
- broader export support

### Acceptance criteria

- user can complete import -> extract -> review -> export in one clear flow
- low-confidence fields are visible and editable
- templates feel reusable, not temporary
- the page does not imply unrealistic "fully automatic intelligence"

---

## Month 3: Strengthen scanned archive workflows

### Goal

Make searchable PDF plus history the clearest and strongest growth path.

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
- OCRTools' local-first archive value is obvious

---

## 10. Explicit "Do Not Do Now" List

To stay focused, avoid expanding these areas during the next 3 months unless directly required by the main direction:

- more random PDF utilities
- chat-first AI features
- homepage emphasis on image matting
- broad office-suite positioning
- claiming cloud-level structured intelligence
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
- local-first archive language

Avoid generic "tools" wording whenever possible.

### Task 4

Adjust card emphasis:

- strongest visual weight for searchable PDF / scanned archive work
- strong but secondary weight for OCR extraction and review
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

## Phase 3: OCR extraction workflow strengthening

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
- searchable PDF conversion is visually treated as the strongest workflow
- OCR extraction and review are clearly supported without overclaiming automation
- supporting tools no longer dominate the homepage
- recent task history is visible and useful
- model management appears supportive, not central
- product wording reflects a local document workflow product, not a random toolbox

---

## 13. Recommended First Build Order

If development time is limited, do the work in this order:

1. homepage information architecture
2. homepage copy rewrite
3. recent tasks module
4. navigation renaming
5. searchable PDF workflow polish
6. OCR extraction review UI
7. store listing rewrite

---

## 14. Final North Star

OCRTools should aim to become:

**The best local-first Windows workspace for scanned document digitization, searchable archiving, and reviewable OCR workflows for sensitive files.**

That is narrow enough to be memorable and realistic enough to deliver well.
