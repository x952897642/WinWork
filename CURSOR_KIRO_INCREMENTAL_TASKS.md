# OCRTools Incremental Tasks For Cursor Or Kiro

## Purpose

This file breaks the product repositioning work into small implementation tasks that can be handed to Cursor or Kiro one by one.

Each task is designed to be:

- narrow in scope
- easy to review
- hard to misunderstand
- less likely to cause unrelated churn

Use the tasks in order.

Do not give all tasks at once unless you explicitly want a large refactor.

---

## How To Use

For each task below:

1. copy the task block
2. send it to Cursor or Kiro
3. let it finish
4. review the result
5. move to the next task

Recommended workflow:

- finish Task 1 and Task 2 first
- validate homepage structure
- then continue to history and workflow enhancements

---

## Task 1: Audit Current Homepage And Navigation

### Send this to Cursor / Kiro

```md
Please audit the current OCRTools homepage and navigation structure.

Project goal:
We are repositioning OCRTools away from a generic toolbox and toward a local-first document processing workspace focused on invoices, scanned files, searchable PDFs, and batch OCR.

Your task:
1. Inspect the current homepage implementation and main window navigation.
2. Summarize:
   - current homepage sections
   - current tool ordering
   - current navigation items
   - which tools appear to be primary
   - which tools should become secondary utilities
3. Do not modify any code yet.

Please output:
- a short implementation audit
- a proposed grouping of tools into:
  - primary scenarios
  - supporting workflow pages
  - secondary utilities
- a list of files that will likely need to change

Constraints:
- no code edits
- no speculative refactors outside homepage/navigation
- keep the output concrete and based on the existing code
```

### Expected outcome

You should get a code-aware audit before changing anything.

---

## Task 2: Rebuild Homepage Information Architecture

### Send this to Cursor / Kiro

```md
Please redesign the OCRTools homepage information architecture.

Project goal:
The homepage should stop looking like a generic tool grid and instead communicate that OCRTools is for:
- invoice / receipt processing
- scanned file digitization
- image and batch OCR
- local history and workflow continuity

Implement these homepage sections in this order:
1. hero area
2. core scenarios
3. recent tasks
4. supporting tools
5. model/engine summary

Requirements:
- The first screen should emphasize 3 primary scenarios:
  - 票据批量识别
  - 扫描件转可搜索 PDF
  - 图片文字提取
- Existing utility tools should move into a lower-priority section.
- Do not delete existing tools.
- Reuse current app styles and local UI patterns when possible.
- Keep the implementation scoped to homepage-related files unless a small navigation helper change is necessary.

Suggested hero copy:
- Title: 票据与扫描件处理
- Subtitle: 批量识别发票和扫描件，导出 Excel，生成可搜索 PDF，并保留处理记录。

Suggested scenario card copy:
1. 票据批量识别
   导入发票、收据或报销单，按模板提取字段并导出 Excel。
2. 扫描件转可搜索 PDF
   将扫描 PDF 或图片 PDF 转换为可搜索、可复制文本的归档文件。
3. 图片文字提取
   从截图、照片或扫描图中提取文字，支持批量 OCR 和结果导出。

Please deliver:
- updated homepage UI
- a short summary of changed files
- any assumptions made

Constraints:
- do not redesign unrelated tool pages
- do not add new backend systems
- do not remove existing functionality
```

### Expected outcome

Homepage becomes scenario-led instead of tool-led.

---

## Task 3: Add A Recent Tasks Module To Homepage

### Send this to Cursor / Kiro

```md
Please implement a recent tasks section on the OCRTools homepage using existing history capabilities.

Goal:
OCRTools should feel like a workflow product, not a one-off utility.

Requirements:
1. Add a homepage section called 最近处理.
2. Use existing history data if available.
3. Show a short list of recent items, ideally including:
   - title
   - task type
   - processed time
   - success/file count if available
4. Add an action such as:
   - 重新打开
   - 查看全部
5. If there is no data, show a helpful empty state.

Suggested empty state:
这里会显示你最近处理过的票据、扫描件和 OCR 任务。

Constraints:
- do not create a large new persistence system
- prefer reusing existing history repositories/services
- keep the homepage UI visually consistent with the current app
- do not expand scope into a full history redesign

Please deliver:
- the recent tasks homepage section
- a brief explanation of how it pulls data
- a list of changed files
```

### Expected outcome

Homepage gains continuity and feels more professional.

---

## Task 4: Rename Navigation And Reduce "Toolbox" Feel

### Send this to Cursor / Kiro

```md
Please clean up the main OCRTools navigation labels and wording so the product reads less like a toolbox and more like a document workflow app.

Goal:
Use user-facing labels that reflect document work, not internal technical concepts.

Requirements:
1. Review the current main navigation labels.
2. Update them where needed toward this structure:
   - 首页
   - 处理记录
   - 模型与引擎
   - 设置
3. If there are labels such as AI, Demo, Chat Test, or other experimental wording in the main path, reduce their prominence or rename them more product-appropriately.
4. Do not remove features unless necessary; focus on wording and placement.

Constraints:
- keep code changes scoped to navigation and visible labels
- do not redesign unrelated pages
- do not break existing navigation targets

Please deliver:
- updated labels
- short summary of wording changes
- note any parts that still need later product decisions
```

### Expected outcome

The app sounds more product-focused and less experimental.

---

## Task 5: Reorganize Homepage Tool Presentation By Priority

### Send this to Cursor / Kiro

```md
Please reorganize how tools are presented on the OCRTools homepage by priority.

Goal:
Users should clearly understand which capabilities are the flagship workflows and which are supporting utilities.

Required grouping:

Primary scenarios:
- 票据批量识别
- 扫描件转可搜索 PDF
- 图片文字提取

Secondary utilities:
- PDF 合并
- PDF 拆分
- PDF 压缩
- PDF 转图片
- 图片转 PDF
- 批量抠图

Implementation guidance:
- primary scenarios should be larger, stronger, and higher on the page
- secondary utilities should be lower on the page and more compact
- do not remove the existing search box unless you have a strong UI reason and mention it explicitly

Constraints:
- no backend changes
- no new tool pages
- focus on visual hierarchy and grouping only

Please deliver:
- updated homepage grouping
- short summary of how priority is expressed in the UI
```

### Expected outcome

The homepage hierarchy matches the product strategy.

---

## Task 6: Strengthen Invoice Batch Recognition As A Flagship Workflow

### Send this to Cursor / Kiro

```md
Please review and improve the invoice batch recognition page so it feels like a flagship workflow rather than a technical utility.

Goal:
Invoice batch recognition should become one of OCRTools' strongest user journeys.

Focus areas:
1. identify friction in:
   - template selection
   - field review
   - export flow
2. improve the page with small but meaningful UX upgrades
3. make the flow clearer:
   - import files
   - choose template
   - run recognition
   - review fields
   - export results

Preferred improvements:
- clearer step structure
- more visible low-confidence or risky fields
- better export call-to-action
- better empty states or instructions

Constraints:
- do not rewrite the underlying recognition engine
- avoid major architectural changes
- focus on the existing page and existing workflow
- keep changes scoped to invoice-related UI and supporting code

Please deliver:
- improved invoice batch workflow UI
- short summary of changes
- what user friction was reduced
```

### Expected outcome

This page starts feeling like a product core, not just a feature.

---

## Task 7: Add A Low-Confidence Review Experience For Invoice Results

### Send this to Cursor / Kiro

```md
Please add or improve a low-confidence review experience for invoice batch recognition results.

Goal:
After OCR extraction, users should be able to quickly find fields that may need manual checking.

Requirements:
1. Surface low-confidence fields clearly.
2. Make them visually distinct from confident fields.
3. Support fast review/editing in the current workflow.
4. Keep the implementation lightweight and based on existing data if confidence is already available.

Nice-to-have if practical:
- a small review summary
- count of fields needing review
- a simple "待复核" concept in the UI

Constraints:
- do not build a huge new subsystem
- reuse current OCR field/result data structures
- keep changes focused on invoice workflow

Please deliver:
- the review UX
- changed files
- summary of how low-confidence is determined and displayed
```

### Expected outcome

The invoice page becomes much more business-usable.

---

## Task 8: Improve Template Lifecycle For Invoice Processing

### Send this to Cursor / Kiro

```md
Please improve the invoice template workflow so templates feel reusable and manageable.

Goal:
Templates should feel like durable assets, not temporary setup details.

Focus on these improvements if feasible within the current codebase:
- duplicate template
- clearer template naming
- template import
- template export
- better template list usability

Constraints:
- do not overengineer a marketplace or cloud sync
- keep it local-first
- stay close to existing template repository patterns

Please deliver:
- the implemented template management improvements
- any limitations left for a later phase
- list of changed files
```

### Expected outcome

Template usage becomes more repeatable and professional.

---

## Task 9: Improve Searchable PDF Workflow Clarity

### Send this to Cursor / Kiro

```md
Please improve the searchable PDF conversion workflow so it feels clearer and more complete for batch archive work.

Goal:
The user should understand what to import, where the output goes, what progress is happening, and what to do when the task finishes.

Focus areas:
1. better empty state
2. clearer output location communication
3. better progress and completion messaging
4. stronger post-task actions

Suggested post-task actions if practical:
- 打开输出目录
- 复制输出路径
- 继续处理下一批

Constraints:
- do not replace the current conversion engine
- do not change unrelated OCR pages
- focus on UX clarity and workflow completion

Please deliver:
- updated searchable PDF page UX
- summary of improvements
- changed files
```

### Expected outcome

Searchable PDF becomes a stronger archive-oriented workflow.

---

## Task 10: Improve History Page For Workflow Continuity

### Send this to Cursor / Kiro

```md
Please improve the OCRTools history page so it better supports workflow continuity.

Goal:
History should feel like a real work archive, not just a technical log list.

Focus areas:
1. make list items easier to scan
2. improve clarity of task type and result status
3. strengthen reopen / continue actions
4. improve empty states or no-selection states

Constraints:
- do not redesign the whole data layer
- keep history functionality compatible with existing records
- focus on UI and workflow clarity

Please deliver:
- updated history page improvements
- summary of UX changes
- changed files
```

### Expected outcome

Users can resume work more naturally.

---

## Task 11: Rewrite Store And Product Copy In-App

### Send this to Cursor / Kiro

```md
Please review user-facing product copy in the app and align it with the new product positioning.

Positioning:
OCRTools is a local-first Chinese document processing workspace focused on invoices, scanned files, searchable PDFs, and batch OCR.

Please:
1. identify homepage and major-entry copy that still reads like a generic toolbox
2. rewrite the most important visible copy to match the new direction
3. prefer scenario language over generic "tools" language

Examples of preferred language:
- 票据处理
- 扫描件归档
- 批量识别
- 导出结果
- 处理记录

Constraints:
- focus on high-visibility copy first
- do not rewrite every string in the app unless necessary
- keep Chinese copy concise and product-oriented

Please deliver:
- list of changed copy
- files updated
- any strings that should be updated later in a broader localization pass
```

### Expected outcome

The product message becomes consistent.

---

## Task 12: Final Homepage Polish Pass

### Send this to Cursor / Kiro

```md
Please do a final polish pass on the OCRTools homepage after the earlier restructuring tasks.

Goal:
The homepage should feel coherent, intentional, and clearly aligned with the product direction.

Please review:
1. visual hierarchy
2. section spacing
3. card emphasis
4. headline clarity
5. action button clarity
6. mobile/small-window and normal desktop behavior if relevant

Constraints:
- do not introduce a brand new visual system
- stay consistent with current app styles
- keep scope to homepage polish only

Please deliver:
- final homepage polish changes
- list of changed files
- brief explanation of what improved
```

### Expected outcome

You get a cleaner final presentation instead of stopping at functional restructuring.

---

## Recommended Execution Order

Run the tasks in this order:

1. Task 1
2. Task 2
3. Task 3
4. Task 4
5. Task 5
6. Task 6
7. Task 7
8. Task 8
9. Task 9
10. Task 10
11. Task 11
12. Task 12

---

## Review Checklist After Each Task

After each task, check:

- did it stay within scope?
- did it avoid unrelated refactors?
- did it preserve existing functionality?
- did it move the product closer to invoices + scanned files + workflow continuity?

If a task starts drifting into broad redesign, stop and split it again.

---

## Final Goal

When these tasks are complete, OCRTools should feel less like:

- a random utility toolbox

and more like:

- a focused local-first workflow product for invoice handling and scanned document digitization

