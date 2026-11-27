# AI CV Tailor — working tailoring prototype

Local C# / .NET 9 WPF application for importing PDF CVs, tailoring selected sections with a connected ChatGPT account, reviewing suggestions, previewing the edited layout and exporting an edited PDF. Import, manual editing, saving and export run locally; AI requests send the prepared text to OpenAI.

## Run

Double-click **Start CV Tailor.cmd**. The launcher prefers the latest design-aware build in `bin/Design/CvTailor.Wpf.exe`, with the original Release build as fallback. This build uses the installed .NET 9 Desktop Runtime and Microsoft Edge WebView2 Runtime. An already-running older WinForms window is not upgraded in place; launch the new WPF executable when ready.

1. Choose **Open PDF**, drop a PDF onto the app's toolbar, or copy a PDF file in Explorer and choose **Paste PDF**. Clipboard plain text is not a PDF import.
2. **Original PDF** shows the actual document, including graphics, colors and borders.
3. **Editable layout** shows extracted text at its detected page coordinates. Select a block in the preview or list; edit its text, section, heading status, font size or position and click **Apply changes**. Valid drafts are also committed when changing selection, switching pages, or saving. Invalid numbers keep the draft in place and show a status message. Coordinates and sizes are PDF points (72 points per inch).
4. Drag text blocks in the detected layout to make space. Add or remove blocks with the sidebar buttons. The Page dropdown selects the reconstructed page; the original viewer has its own page navigation.
5. **Save project** writes the layout and current valid editor changes to JSON. **Open project** restores it, including projects saved in the WinForms prototype. Keep the source PDF in its original location for the original preview.

**Try sample** creates a fictional two-page CV with a two-column second page.

## Tailor a CV to a job

1. Import a PDF and check the section labels. A block's section can be corrected in the sidebar. Related non-heading lines are grouped into sections using their page and heading.
2. Choose **Tailor to a job**. Paste the job description and choose a profile limit of **3, 4 or 5 lines** (default: 4). Add tone preferences if wanted.
3. Profile and Skills are selected by default. Select Experience, Projects or other detected sections when needed. Select a row to inspect its current text. If labels are wrong, close the dialog and correct them in the main editor.
4. Select your saved ChatGPT account and **Load models**. Choose a model. Use Connection settings if sign-in is needed.
5. **Preview request** prepares the exact instructions and JSON locally. **Tailor my CV** sends them to OpenAI using the selected account's ChatGPT plan or available credits.
6. In **Review suggestions**, compare before/after text, edit text suggestions and uncheck changes you do not want. Skills are selected from the original CV's skill candidates; the model cannot introduce new skill IDs or rewrite their names.
7. Choose **Apply selected & preview**. The app wraps text using the preview font and width, checks the profile line limit, shifts following same-column blocks and rejects page overflow or interleaved sections. A rejection changes nothing; shorten the suggestion or adjust the section labels and try again.
8. Inspect **Editable layout**, then **Export edited PDF**. **Undo tailoring** restores the layout from before the last application, including undoing any later manual layout edits. This single undo snapshot lasts only for the open session.
9. **Save project** saves the original snapshot, edited pages, job description, line limit and preferences. AI credentials are never included.

The original import is a separate snapshot and remains unchanged across tailoring runs. Requests include original wording to preserve voice, the current text for the requested sections, and relevant original/current sections as factual context. Contact and unassigned sections, PDF bytes, geometry and local file paths are excluded. Existing projects without a baseline capture their current saved layout when first opened by this version and are labeled accordingly; the app does not pretend this is the untouched imported CV.

The AI is instructed not to invent facts, qualifications, dates, metrics or skill levels, and to avoid generic CV clichés. Structural checks verify section/evidence IDs and skill choices, but do **not** prove every generated claim is true. Review the wording before applying. No changes are applied automatically on an AI response.

## PDF export

**Export edited PDF** writes all edited pages with the same reconstructed text layout used by the preview, without block outlines, section badges or editor instructions. It preserves the original source file by requiring a different output path. Pages must currently share the same dimensions. The original PDF viewer's built-in Save/Print still operates on the **original** document.

Import and export retain straight stroked rules (including dash patterns), text colors and bold/italic text runs. Common font families are mapped to local Arial, Times New Roman or Courier New; embedded fonts, images, filled backgrounds and complex graphics are not reconstructed. Imported lines retain their line boundaries; tailored sections are measured and wrapped locally using Arial. Automatic page creation, DOCX export/import, OCR and section-specific chat refinement remain future work.

## ChatGPT connection test

Choose **Connect AI · ChatGPT** in the top-right corner, then **Continue with ChatGPT**. Complete authentication and permission approval yourself in the system browser. The app validates the returned identity, loads the account's model catalog, and tests the first listed model. You can select a different model and run **Test connection** again.

The complete test prompt is **Reply with exactly OK.** It contains no CV, job description, local files or source code. Eligible requests use your ChatGPT plan or available credits; **Manage ChatGPT usage and app access** opens the relevant settings. Account/app/region eligibility and model access are verified by the real service, not assumed from a successful browser login. Only a completed AI response marks the connection as verified.

- Windows DPAPI protects credentials for the current Windows user in `%LOCALAPPDATA%\CvTailor\Auth\accounts.dat`, separate from CV projects. Never share that file.
- Account registrations retain their own client IDs, verified identities and tokens. The host ID remains stable across app restarts.
- Refresh operations use an exclusive local lock to prevent rotating-token races between app windows.
- **Sign out** attempts session revocation and clears local tokens. If remote revocation cannot be confirmed, the app says so and directs you to ChatGPT settings. Registration metadata remains for later sign-in.
- **Cancel** ends a pending connection operation. Browser sign-in attempts expire after five minutes.
- The standalone connection test never sends your CV. A tailoring request sends the job and prepared CV text only when you click **Tailor my CV**.

The integration follows OpenAI's [local-app registration flow](https://developers.openai.com/siwc/token-sharing-open-source/sign-in), [account/session guidance](https://developers.openai.com/siwc/token-sharing-open-source/profiles-and-sessions), and [model and inference contract](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference).

## Scope and limitations

- PdfPig extracts text lines, font names/sizes, page dimensions and bounding boxes. Known English headings and nearby text positions provide suggested section labels; correct them manually as needed.
- The editable preview retains detected text emphasis/colors and straight decorative rules. Font substitution and unsupported complex graphics mean it is still an approximation; the Original PDF tab provides the exact visual reference.
- Scanned/image-only PDFs need OCR, which is not implemented. Pages with no extractable text are reported; their originals can still be viewed.
- Complex columns, rotated text, RTL text, unusual spacing and unfamiliar headings may need corrections. Applying section suggestions shifts subsequent text in the same column, but does not automatically paginate; manual block edits remain free-positioned.
- DOCX export/import, OCR and conversational refinement are not yet implemented.
- Projects are local JSON with a source-file reference. They are not self-contained PDF templates yet.

## Build and checks

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD '.dotnet'
dotnet restore
dotnet build --configuration Release --no-restore
Start-Process -FilePath '.\bin\Release\net9.0-windows\CvTailor.Wpf.exe' -ArgumentList '--self-test' -WindowStyle Hidden -Wait
Get-Content TestResults\results.txt
Start-Process -FilePath '.\bin\Release\net9.0-windows\CvTailor.Wpf.exe' -ArgumentList '--ui-test' -WindowStyle Hidden -Wait
Get-Content TestResults\wpf-results.txt
Start-Process -FilePath '.\bin\Release\net9.0-windows\CvTailor.Wpf.exe' -ArgumentList '--preview-test' -WindowStyle Hidden -Wait
Get-Content TestResults\preview-results.txt
Start-Process -FilePath '.\bin\Release\net9.0-windows\CvTailor.Wpf.exe' -ArgumentList '--auth-test' -WindowStyle Hidden -Wait
Get-Content TestResults\auth-results.txt
Start-Process -FilePath '.\bin\Release\net9.0-windows\CvTailor.Wpf.exe' -ArgumentList '--tailor-test' -WindowStyle Hidden -Wait
Get-Content TestResults\tailoring-results.txt
```

The smoke checks generate PDF fixtures and verify multipage extraction, heading recognition (including centered headings), body association, column separation, geometry, edited JSON round trips, HTML escaping, blank pages and invalid PDF rejection.

WPF checks exercise draft preservation, input validation, page navigation, project loading and layout sizes without showing a desktop window. Preview checks use a non-activating offscreen window to exercise WebView2 HTML/PDF navigation, position messages, and clean two-page edited PDF export without mouse or keyboard input.

Tailoring tests verify grouping, baseline preservation across repeated runs, contact/path exclusion, source-only skill selection, structured response validation, measured line limits, page-overflow rejection, transactional changes, save/load and the review editor. `--tailor-live-test` sends only a fictional sample CV and fictional job using the active saved account, consumes ChatGPT plan usage, validates the returned suggestions and applies them to the fixture. This test has passed with GPT-6.2-Sol.

Authentication checks use synthetic credentials and a mock AI server. They verify PKCE, the local HTTP callback, state/client/consent checks, JWT signature/audience/nonce/expiry, Windows-encrypted storage, locking, model filtering and successful/failed/interrupted streaming responses. The local callback requires localhost socket access; a network-restricted sandbox may block it.

`CvTailor.Wpf.exe --connect-test` starts the real interactive connection flow. This requires your own browser sign-in and consent. It writes only a sanitized progress summary to `TestResults/live-connection.json`; no OAuth URL, account identity or credentials are written there.

## Files

- `PdfImporter.cs`: local PDF extraction and section heuristics.
- `DocumentModel.cs`: provider-independent document/page/text model.
- `LayoutPreview.cs`: offline HTML preview with block selection and drag messages.
- `MainWindow.xaml` / `MainWindow.xaml.cs`: WPF workspace and PDF editing interactions.
- `ProjectStore.cs`: validated JSON loading and atomic file replacement on save.
- `SmokeTests.cs`: fictional demo PDF and executable smoke checks.
- `WpfSmokeTests.cs`: offscreen WPF editor tests and layout rendering.
- `ConnectionWindow.xaml` / `.xaml.cs`: account selection, browser sign-in, model selection and connection test.
- `Ai/`: loopback OAuth, identity validation, protected credentials and Responses streaming.
- `AuthSmokeTests.cs`: synthetic authentication and AI-transport checks.
- `TailorWindow.xaml` / `.xaml.cs`: job entry, model selection, request inspection and editable suggestion review.
- `Tailoring/`: original snapshots, section grouping, skill choices, prompt/response contract and measured section reflow.
- `TailoringSmokeTests.cs`: offline and live fictional-CV tailoring checks.

Libraries: [PdfPig](https://github.com/UglyToad/PdfPig) and [Microsoft WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/).

## Designed CV recognition

Categorized skills are separate tailoring targets and retain bold category labels. Skill selections are restricted to the original category. Experience and project entries with a bold title followed by a pipe separator are detected separately; titles remain fixed while descriptions can be tailored. Decorative rules shift with following content, including both halves around centered headings. Text that is not changed retains its original emphasis; rewritten paragraphs use the section's base style.

Re-import the original PDF to obtain these new design and entry details; older saved projects do not contain them. Detection remains heuristic. Inspect labels, especially on unfamiliar templates. The offline design test accepts a local PDF path: `--design-test <path>`. It writes private results under the ignored TestResults folder and makes no AI requests.

