# AI CV Tailor

A Windows desktop app that tailors an existing CV to a job description while keeping the person behind it. Built with **C# / .NET 9, WPF, PdfPig and WebView2**.

**Status: working prototype.** The import → AI suggestions → review → preview → PDF export workflow is implemented. The app manages document layout; AI suggests content changes.

## What works today

- Import text-based PDFs and detect headings, sections, individual job/project entries and categorized skills.
- Edit text or drag blocks, with an original-PDF reference and an editable preview.
- Retain detected text colors, bold/italic emphasis, and solid/dashed rules.
- Paste a job description, select sections, and request a concise profile with a 3–5 line limit.
- Keep an original CV snapshot as context; restrict skill suggestions to existing skills in their original categories.
- Review and edit suggestions before applying them, undo the last tailoring, save a JSON project, and export an edited PDF.

## Run locally

Requires **Windows**, the **.NET 9 SDK**, and **Microsoft Edge WebView2 Runtime**. Download or clone this repository, open PowerShell in its folder, and run:

```powershell
dotnet restore
dotnet run --project CvTailor.csproj --configuration Release
```

Alternatively, double-click `Start CV Tailor.cmd`. It launches an existing build or builds/runs the source when none is available. Use **Try sample** to explore with a fictional CV.

## How to use it

1. **Open PDF** and inspect **Editable layout**. Correct any section labels or positions that were detected incorrectly.
2. Use **Connect AI · ChatGPT** and complete browser sign-in. Model availability and account eligibility depend on the connected service.
3. Open **Tailor to a job**, paste the job description, select sections, choose a profile line limit, and load/select a model.
4. **Preview request** shows the prepared instructions and data locally. **Tailor my CV** sends the request to AI and consumes connected plan usage or credits.
5. Review the suggestions, edit wording, and choose **Apply selected & preview**. Check the layout, then **Export edited PDF** and/or **Save project**.

Keep the source PDF for the original-document preview. AI instructions discourage invented qualifications, but you must still check generated claims.

## Privacy

Document import, editing and export run locally. AI tailoring sends the job description and prepared CV context to OpenAI; it is not an entirely offline workflow. Login credentials are stored separately using Windows user-level encryption, not in the source or CV project files. Personal documents, test output and credential files are excluded from Git.

## Current limits and next steps

Detection is heuristic and has been tested on a small set of CV layouts. Exact font reproduction, images, complex graphics, unusual columns and RTL layouts are not fully supported. Rewritten paragraphs use the section's base style. Page overflow is checked, but automatic pagination is not implemented.

Planned: broader template support, DOCX import/export, OCR for scanned CVs, section-specific chat editing, additional AI providers and further token optimization.

Local smoke checks cover import, editing, layout, authentication logic and tailoring validation; a live fictional-CV AI test has also passed. See [development notes and test commands](docs/DEVELOPMENT.md).
