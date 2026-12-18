# S1 Studio (`s1-studio`)

**S1 Studio** 是一個開源、不綁定單一廠商（Vendor-neutral）的 Web UI 結構化決策與評估工作台，專為相容於 `/v1/systemone` 協定的結構化決策模型（如 **Cloudflare Workers AI `@cf/cloudflare/clef`**、**Ollama Cloud `clef:27b`**、**Local Ollama `clef`**、**TypeSafe AI `jev-latest`** 及自建端點）打造，並支援 **Google Gemini Decisions API** 的 `gemini-decision-2` 與 `gemini-decision-1`。

- 🌐 **線上使用 (Live Workbench)**：[https://s1-studio.miniasp.com/](https://s1-studio.miniasp.com/)
- 📦 **GitHub Repository**：[https://github.com/doggy8088/s1-studio](https://github.com/doggy8088/s1-studio)
- 📚 **技術文件**：[docs/README.md](docs/README.md)（系統架構、提供者差異、格式對照、測試與部署）
- [決策模型互動評測報告](https://s1-studio.miniasp.com/reports/decision-models-2026-12-18.html) 比較 Gemini Decision 2、Decision 1、`jev-preview` 與 `jev-latest` 的正確率、分級誤差、延遲與用量。可逐案檢視 736 次請求及匯出 JSON，也可下載[單檔 HTML](public/reports/decision-models-2026-12-18.html) 離線閱讀。

---

## ✨ 核心功能亮點

### 1. 端點與連線設定檔管理 (Endpoint Profiles & CORS Proxy)
- 內建六組標準端點範本（支援保留金鑰與 Account ID 的一鍵重置）：
  - **Built-in Sandbox Simulator (No Setup)**：`/api/mock-systemone`（免外部連線與金鑰即可完整體驗機率分佈與兩極化警示）
  - **Cloudflare Workers AI (`@cf/cloudflare/clef`)**：自動依據 `CLOUDFLARE_ACCOUNT_ID` 與所選模型（`@cf/cloudflare/clef`、`@cf/cloudflare/clef-omni`、`@cf/cloudflare/clef-flash`）組合 v4 REST 端點網址
  - **Ollama Cloud (`clef:27b`)**：`https://ollama.com`（預設模型 `clef:27b`，支援從 `/models` 動態探索與本機快取）
  - **Local Ollama (`clef`)**：`http://localhost:11434`（預設採用 Direct Mode 瀏覽器直連、不快取模型清單；內建三態連線診斷：未啟動 / CORS 阻擋 / 尚未下載模型，並提供一鍵透過 HTTP `POST /api/pull` 拉取 `clef` 模型）
  - **TypeSafe AI** 預設使用 `jev-latest`。選單依 `https://api.typesafe.ai/v1/models` 的回應列出模型。要使用 Jev 1.16，請選擇 `jev-preview`，版本對應請見 [TypeSafe AI 模型說明](docs/providers/typesafe-ai.md#模型)。
  - **Microsoft Decision 1.1 (Foundry)**：填入 Microsoft Foundry 資源端點、部署名稱與 API Key，預設經由 Proxy 呼叫。詳見 [Microsoft Decision 1.1](docs/providers/microsoft-decision.md)。
  - **Gemini Decisions API** 預設使用 `gemini-decision-2`，也可選擇 `gemini-decision-1`。兩者都透過 `x-goog-api-key` 驗證，呼叫 `POST https://generativelanguage.googleapis.com/v1beta/decisions`。
- **雙發送模式（Direct Mode / Proxy Mode）**：
  - **Direct Mode**：由瀏覽器直接發送 `fetch` 請求（適合測試本機已設定 `OLLAMA_ORIGINS` 的 Local Ollama）。
  - **Proxy Mode**：透過內建無狀態 `/api/proxy`（正式站採用 Azure Functions，本機與 Cloudflare Pages 也有對應實作）轉發請求，解決雲端 API CORS 阻擋問題，且不留存任何 Payload 與金鑰。
- **URL Deep Link 匯入**：支援以查詢參數自動建立或切換 Profile、載入場景範本，方便其他網站一鍵跳轉測試（詳見下節）。

#### 1.1 從網址一鍵匯入 Profile 與場景範本 (Deep Link)

其他網站或內部文件可直接以查詢參數連結至 S1 Studio，自動建立或切換端點 Profile，並載入指定的場景範本：

| 參數 | 必填 | 說明 |
| --- | --- | --- |
| `profile` | 匯入 Profile 時必填 | Profile 名稱。以名稱比對（先比對完全相同，再忽略大小寫與前後空白）。只傳 `profile` 時，若名稱存在會直接切換。 |
| `baseUrl` | 新增 Profile 時必填 | 端點根網址，例如 `https://api.example.com`；僅接受 `http(s)` 或站內 `/api/...` 路徑。不可包含帳號密碼、查詢字串或 `#` 片段。 |
| `model` | 否 | 預設模型，例如 `clef`、`clef:27b`、`jev-latest`。未指定時新 Profile 會依端點推斷（Ollama Cloud `clef:27b`、TypeSafe AI `jev-latest`、內建模擬器 `clef-simulator-1.0`、Gemini `gemini-decision-2`、Cloudflare 使用其預設模型，其餘 `clef`），既有 Profile 保留原值。 |
| `proxy` | 否 | `1`/`0`、`true`/`false`、`on`/`off`、`yes`/`no`。未指定時，`localhost`、私有 IP 與 `/api/...` 預設 Direct Mode，其餘預設 Proxy Mode。 |
| `accountId` | 否 | Cloudflare Workers AI 的 Account ID。未指定時會嘗試從 `baseUrl` 解析。 |
| `preset` | 否 | 內建或自訂場景範本的完整名稱或 ID。載入後可直接按「執行評估」。 |

> 未提供的欄位不會變更既有 Profile。新增 Profile 時，`model` 會依端點推斷，`proxy` 依上述規則推斷，`apiKey` 一律留空。

**範例（Profile + 場景範本）**：

```text
https://s1-studio.miniasp.com/?profile=My%20Endpoint&baseUrl=https%3A%2F%2Fapi.example.com&model=clef&proxy=1&preset=preset-prompt-injection
```

**範例（只載入場景範本，不變更 Profile）**：

```text
https://s1-studio.miniasp.com/?preset=preset-prompt-injection
```

**匯入行為**：

- **名稱不存在**：建立新 Profile（API Key 一律留空），切換為當前端點，並顯示非阻斷通知。
- **名稱存在且設定相同（忽略 API Key）**：直接切換，不顯示確認視窗。
- **名稱存在但設定不同**：跳出確認視窗。選擇「覆寫並切換」只會更新端點、模型、傳送模式等設定，**本機已儲存的 API Key 會保留**；選擇「保留現有並切換」則不變更任何設定。
- **場景範本**：先以 ID 精確比對，再以完整名稱比對；內建範本優先於自訂範本。名稱或參數值含中文、空白或特殊字元時，請使用 `encodeURIComponent` 編碼。

**內建場景範本 ID（可直接填入 `preset`）**：

| `preset` ID | 範本名稱 |
| --- | --- |
| `preset-support-triage` | 客服工單分類與退款判定 (Support Ticket Triage) |
| `preset-agent-tool-guard` | AI Agent 工具呼叫安全攔截 (Tool Call Moderation) |
| `preset-prompt-injection` | Prompt Injection 與安全風險攔截 (Security Guardrail) |
| `preset-invoice-audit` | 企業採購發票與報銷審核 (Invoice & Expense Audit) |
| `preset-multimodal-bimodal` | 多模態截圖診斷與兩極化分佈測試 (Multimodal & Bimodal Demo) |
| `preset-taiwan-sovereignty` | 臺灣政治與實質治理現況判定 (Sovereignty & Governance Choice) |

> 自訂範本儲存於瀏覽器 IndexedDB，其 ID 由系統產生（格式為 `custom-<timestamp>` 或 `imp-<timestamp>-<序號>`），也可改用完整名稱指定。若自訂範本與內建範本同名，會優先載入內建範本。`local-ollama-clef`、`ollama-cloud-clef` 等為 Profile ID，不可用於 `preset`。

> [!IMPORTANT]
> 基於安全考量，本功能**不接受** `apiKey`、`token`、`secret`、`password`、`authorization` 等敏感參數。若網址帶有這些參數，會自動忽略並從網址移除，同時顯示警告；`baseUrl` 也不可內嵌帳密或敏感查詢參數。API Key 只應儲存在瀏覽器本機，覆寫既有 Profile 時會保留本機金鑰。`baseUrl` 仍可能出現在瀏覽器紀錄或伺服器日誌中，請勿將任何密鑰放在路徑裡。
>
> 匯入完成後，S1 Studio 會使用 `history.replaceState` 移除上述匯入參數，避免重新整理時重複匯入。請只匯入您信任的端點；執行評估時 State 與圖片會傳送至該端點。

### 2. 狀態與多模態視覺輸入 (State & Multimodal Input)
- **State 雙模式**：支援 `Text 純文字` 與 `JSON 結構`（CodeMirror 6 語法高亮與即時格式檢查，送出時自動以原生 JSON Object/Array 封裝而非轉義字串）。
- **Images 視覺輸入**：
  - 支援拖曳上傳或剪貼簿 `⌘V` 貼上 `PNG`、`JPEG`、`WebP` 圖片。
  - 自動剝除 `data:image/...;base64,` 前綴，轉為符合 `/v1/systemone` 規範的純 Base64 字串。
  - 內建容量與解析度防呆檢查：單次上限 **4 張**、單張上限 **4 MiB (16 MP)**、總容量上限 **8 MiB**。

### 3. 決策問題建構器 (Questions Builder)
- 支援單次請求最多 **64 個問題**，即時驗證 Question Key 正規表示式 `^[a-zA-Z0-9_.-]{1,100}$` 與重複鍵名。
- **GUI 表單與 Raw JSON 雙向即時同步**。
- 三種決策原語（Primitives）：
  - `noul`：布林機率評估（`0.000 ~ 1.000`）。
  - `choice`：動態 Key-Value `criteria` 清單，支援 **拖曳排序（Drag-and-drop）** 以控制同分判定（Tie-breaking）優先順序。
  - `score`：動態有序等級陣列（最少 2 個等級），支援拖曳調整等級順序並自動相容陣列或索引物件格式的 `probabilities`。

### 4. 視覺化診斷卡片 (Results & Diagnostics)
- **Noul 結果卡**：顯示 `0.000 ~ 1.000` 機率與進度條，內建 **Threshold 模擬滑桿**（預設 `0.50`），即時預覽 `TRUE (PASS)` 或 `FALSE (REJECT)` 判定。
- **Choice 結果卡**：醒目標示勝出選項、`confidence` 集中度與第一、二名領先幅度，並繪製 100% 橫條機率圖。
- **Score 結果卡**：顯示期望值 `score` 與 `confidence`，並內建 **兩極化分佈偵測（Bimodal Detection）**，當模型在首尾兩端等級同時給出高機率時自動發出警示。

### 5. 開發者工具：匯出、A/B 對比與歷史紀錄 (DX, Compare & History)
- **Code Exporter**：一鍵匯出針對不同供應商最佳化的 `cURL -s ... | jq`、`Python SDK`、`TypeScript SDK` 與 `Native fetch` 程式碼，支援環境變數（如 `$CLOUDFLARE_API_KEY`、`$OLLAMA_API_KEY`、`$TYPESAFE_API_KEY`）或帶入實際金鑰切換。TypeSafe AI 使用官方 SDK（Python `typesafe-sdk`、TypeScript `@typesafe-ai/sdk`），Gemini 使用 `google-genai`／`@google/genai`，其他 SystemOne 端點則產生 Python `requests` 與原生 `fetch` 範例。
- **A/B 端點對比模式 (Compare Mode)**：同時選擇兩個 Profile 平行發送請求，並排比對延遲（Latency ms）、勝出選項與機率分佈差異。
- **內建六大測試場景範本 (Presets) 與 IndexedDB History**：
  1. 客服工單分流與退款審核 (Customer Support Triage)
  2. 內容安全與 Prompt Injection 攔截 (Trust & Safety Guardrail)
  3. 雙極化爭議評論分析 (Bimodal Polarization Stress Test)
  4. 多模態收據與圖片理解 (Multimodal Receipt & Vision Triage)
  5. SaaS 採購意向與銷售線索評分 (B2B Lead Qualification)
  6. 臺灣政治與實質治理現況判定 (Sovereignty & Governance Choice)

---

## 🔷 Gemini Decisions API 支援

S1 Studio 可直接呼叫 Google AI Studio 的 [Gemini Decisions API](https://aistudio.google.com/docs/decisions-api)。編輯器、場景範本與歷史紀錄仍沿用 SystemOne 格式，送出請求時才轉換為 Gemini 格式，因此同一份問題可在 A/B 對比模式下同時比較 Gemini 與其他端點。

**設定步驟**：

1. 到 [Google AI Studio](https://aistudio.google.com/apikey) 建立 API Key。
2. 開啟「端點與金鑰設定」，選擇內建的 **Gemini Decisions API** Profile，填入 API Key（只會存在本機瀏覽器 LocalStorage）。
3. 在「預設模型名稱」選擇 `gemini-decision-2` 或 `gemini-decision-1`。新設定預設使用 `gemini-decision-2`，已設定金鑰的舊設定檔保留原有模型。內建設定檔預設使用 Direct Mode，也可切換為 Proxy Mode。

**格式轉換對照**：

| S1 Studio（SystemOne） | Gemini Decisions API |
| --- | --- |
| `POST {baseUrl}/v1/systemone`、`Authorization: Bearer` | `POST /v1beta/decisions`、`x-goog-api-key` |
| `state`（文字或 JSON） | `input`（JSON 會序列化為文字） |
| `images`（base64） | `input` 內容區塊陣列：`{"type": "image", "data", "mime_type"}`，MIME 由檔頭自動判斷 |
| noul `criteria.true` / `criteria.false` | `criteria.true_description` / `criteria.false_description` |
| choice 選項描述 `null` | 空字串 `""` |
| 回應 `usage.input_tokens` | 由 `usage.total_input_tokens` 對應 |

**注意事項**：

- **Question Key**：Gemini 只接受英數、`_` 與 `-`，長度 1 到 64 字元，不可含 `.`。不符合時會在送出前直接提示，不會發出請求。
- **Choice 同分判定**：Gemini 會先將選項 Key 依字母（UTF-8 位元組）排序再評估，完全同分時取字母序最前面的 Key，與編輯器「排在前面的選項優先」的規則不同。
- **Score 分數**：Gemini 回傳的 `score` 是依機率加權的等級索引（範圍 0 到「等級數 − 1」），不是 0 到 1 的比例，結果卡片的指標位置已依此換算。
- **程式碼匯出**：cURL 與 fetch 範例使用 `x-goog-api-key: $GEMINI_API_KEY`；Python 範例使用 `google-genai`（3.2 以上）的 `client.decisions.create`，TypeScript SDK 範例使用 `@google/genai` 的 `ai.decisions.create`。

---

## 💻 本機 Ollama (`localhost:11434`) 跨域設定指南

當您在雲端網頁（`https://s1-studio.miniasp.com`）直接連線至自己電腦上的 `http://localhost:11434` 時，必須讓本機 Ollama 允許瀏覽器 `Origin` 跨域存取：

- **macOS (Ollama.app 背景常駐服務)**：
  ```bash
  launchctl setenv OLLAMA_ORIGINS "*"
  killall Ollama && open -a Ollama
  ```
- **macOS / Linux CLI (`ollama serve`)**：
  ```bash
  OLLAMA_ORIGINS="*" ollama serve
  ```
- **Windows PowerShell**：
  ```powershell
  [System.Environment]::SetEnvironmentVariable("OLLAMA_ORIGINS", "*", "User")
  # 設定後請重新啟動 Ollama
  ```

---

## 🚀 快速啟動

```bash
# 安裝依賴
make install

# 啟動開發伺服器 (http://localhost:3000)
make dev

# 執行單元與回歸測試 (bun test)
make test

# 設定 GEMINI_API_KEY 時，會一併執行呼叫真實 Gemini Decisions API 的整合測試
GEMINI_API_KEY=... make test

# 執行完整檢查 (TypeScript + ESLint + 測試 + Next.js Build)
make check

# 建置 Cloudflare Pages 靜態匯出 (out/)
make cf-build
```

---

## 部署至 Azure Functions

正式站 [s1-studio.miniasp.com](https://s1-studio.miniasp.com/) 使用台灣北部的 Azure Functions Flex Consumption。單一 .NET 11 應用程式提供 Next.js 靜態前端、模型代理與內建模擬器。Cloudflare 負責 DNS，CNAME 採 DNS Only。

登入 Azure CLI 並確認使用正確的訂用帳戶後，執行 `make azure-deploy` 建置、部署與驗證。詳見[部署與回復流程](docs/azure.md)。

## Cloudflare Pages 備援部署

本專案已完整配置 **Cloudflare Pages 靜態匯出 (`out/`) + Cloudflare Pages Functions (`functions/api/*`)**：

- `functions/api/proxy.ts` 會自動部署為 Cloudflare Edge Worker `/api/proxy`，負責無狀態代理轉發 SystemOne、Gemini Decisions 與 Microsoft Foundry 決策請求。
- `functions/api/mock-systemone/v1/systemone.ts` 會自動部署為 `/api/mock-systemone/v1/systemone` 內建沙盒模擬端點。

```bash
make cf-deploy
```

### CI/CD（GitHub Actions）

`.github/workflows/deploy-cloudflare-pages.yml` 會在 push 到 `main`、對 `main` 發 Pull Request 或手動觸發時執行：

1. 安裝依賴（`bun install --frozen-lockfile`）
2. 型別檢查（`make typecheck`）
3. 程式碼檢查（`make lint`）
4. 單元與回歸測試（`make test`）
5. 建置 Cloudflare Pages 靜態匯出（`make cf-build`）
6. 部署至 Cloudflare Pages（需要 `CLOUDFLARE_API_TOKEN` 與 `CLOUDFLARE_ACCOUNT_ID` 兩個 Secret）

任一步驟失敗就不會部署。若在 Repository Secrets 設定 `GEMINI_API_KEY`，CI 也會執行 Gemini Decisions API 的真實整合測試；未設定時這些測試會自動略過。

---

## 📄 授權條款與版權宣告 (License & Copyright)

- 本專案採用 [MIT License](./LICENSE) 開源授權。
- Copyright © 2026 [Will 保哥](https://blog.miniasp.com/). All rights reserved.
- All third-party trademarks (Ollama, Cloudflare, TypeSafe AI) belong to their respective owners.
