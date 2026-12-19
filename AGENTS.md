# AGENTS.md — S1 Studio 專案規範

**自 2026-12-19 起，[正式站](https://s1-studio.miniasp.com/) 已遷移至 Azure 台灣北部。** 舊 Cloudflare Pages 專案與自訂網域綁定均已移除。正式發布使用 `make azure-deploy`，請勿執行 `make cf-deploy` 發布正式站或將 DNS 指回舊 Pages 網址。

* * *

## 1. 正式環境與維運

| 項目 | 設定 |
| --- | --- |
| 資源群組與區域 | `rg-s1-studio-twn`、`taiwannorth` |
| Function App | `func-s1-studio-twn`，預設網址為 <https://func-s1-studio-twn.azurewebsites.net/> |
| 執行環境 | Linux、Azure Functions v4、.NET 11 隔離處理序 `dotnet-isolated` |
| 方案 | Flex Consumption `FC1`，每個執行個體 2,048 MB，最多 40 個，未配置常駐執行個體 |
| 儲存體 | Standard LRS，主機與部署套件使用系統指派受控識別。保留 `AzureWebJobsStorage__accountName` 與 `AzureWebJobsDisableHomepage=true` |
| DNS | Cloudflare 的 `s1-studio.miniasp.com` 使用 **DNS Only**，CNAME 直接指向 `func-s1-studio-twn.azurewebsites.net`。保留 `asuid.s1-studio.miniasp.com` 的 Azure 驗證 TXT |
| HTTPS | Azure App Service Managed Certificate `s1-studio-managed`，使用 SNI 繫結。維持直接 CNAME 以利續期 |

- **代理允許清單** 由 [Proxy.cs](azure/S1Studio/Proxy.cs) 的內建規則與 Function App 的 `S1_PROXY_HOSTS` 共同決定。遇到主機未列入清單時，先核對現值，再以逗號分隔追加可信任的公開 HTTPS 主機名稱。保留既有項目，只填主機名稱，不含協定、連接埠或路徑。本機 Ollama 使用 Direct Mode。
- **設定與金鑰** 留在各自的部署或瀏覽器環境。公開儲存庫不存放供應商金鑰、連線字串或正式站的自訂主機清單。Azure 預設網址與正式網域各自使用獨立的瀏覽器儲存空間。

* * *

## 2. 程式架構與相容性

正式站的前端、評測報告及兩條 API 共用一個 Function App。[Studio.cs](azure/S1Studio/Studio.cs) 負責路由，[StaticSite.cs](azure/S1Studio/StaticSite.cs) 提供封裝在 `site/` 的靜態檔案。

| 環境 | `/api/proxy` | `/api/mock-systemone/v1/systemone` |
| --- | --- | --- |
| Azure 正式站 | [Proxy.cs](azure/S1Studio/Proxy.cs) | [Simulator.cs](azure/S1Studio/Simulator.cs) |
| Next.js 本機開發 `make dev` | [Route Handler](src/app/api/proxy/route.ts) | [Route Handler](src/app/api/mock-systemone/v1/systemone/route.ts) |
| Cloudflare Pages 相容實作 | [Pages Function](functions/api/proxy.ts) | [Pages Function](functions/api/mock-systemone/v1/systemone.ts) |

**修改任一 API 時，必須同步維護三套實作的請求、回應與錯誤處理。** 保留各環境的連線限制。若發布內容包含代理變更，部署後另行驗證模型探索與實際決策轉送。

- `make cf-build` 透過 [build-cf-pages.sh](scripts/build-cf-pages.sh) 將 Next.js 前端靜態匯出至 `out/`。這個步驟仍供 Azure 使用，不會發布到 Cloudflare。
- `make azure-build` 會先執行 `make cf-build`，再由 [package-azure.sh](scripts/package-azure.sh) 將 `dotnet publish` 產物與靜態前端封裝成 `build/s1-studio.zip`。

* * *

## 3. 版本與提交前檢查

1. **每次 AI 代理修改程式碼，必須在提交或結束任務前遞增 [package.json](package.json) 的 patch 版本。** 執行 `make bump-patch` 或手動遞增最後一碼。`package.json` 是唯一版本來源，[next.config.ts](next.config.ts) 將 `NEXT_PUBLIC_APP_VERSION` 與 `NEXT_PUBLIC_GIT_SHA` 提供給頁尾。
2. 提交程式碼前執行 `make check` 和 `make cf-build`，確認 TypeScript、ESLint、測試、Next.js 建置與靜態匯出均通過。執行 `make azure-build` 可涵蓋同一次 `make cf-build` 並驗證 .NET 發行封裝。
3. 使用者要求詳細提交紀錄時，使用正體中文（台灣用語）說明動機、影響範圍及驗證結果。

* * *

## 4. 正式發布、驗證與回復

[GitHub Actions](.github/workflows/ci.yml) 只負責測試與建置。**推送到 `main` 不會更新正式站。** 發布時需要 Bun、.NET 11 SDK、Azure CLI、Make 和 zip。從要發布的提交執行下列步驟。

1. 先核對租戶、訂用帳戶、區域與預設網址。[Makefile](Makefile) 預設使用目前的 Azure CLI 訂用帳戶。若以 `AZURE_SUBSCRIPTION` 覆寫，查詢時也要指定相同的 `--subscription`。

   ```sh
   az account show --query '{tenant:tenantId,subscription:id,name:name}'
   az functionapp show -g rg-s1-studio-twn -n func-s1-studio-twn --query '{region:location,host:properties.defaultHostName || defaultHostName}'
   ```

2. 建置並發布。已完成相依套件安裝與檢查時，可從發布步驟開始。

   ```sh
   bun install --frozen-lockfile
   make check
   make azure-deploy
   make azure-smoke AZURE_URL=https://s1-studio.miniasp.com
   ```

3. `make azure-deploy` 會重新封裝、上傳 ZIP 並驗證 Azure 預設網址。最後一行另驗正式網域。[站台驗證](scripts/smoke-azure.ts) 涵蓋版本、快取、評測報告、模擬器及代理基本行為，不會呼叫真實模型。部署完成後核對正式站頁尾版本與 Git SHA。
4. 若需回復，在獨立 Git 工作目錄切換至上一個已驗證的 Azure 提交，依上列流程重新發布並驗證，保持正式網域與憑證設定。詳見 [Azure 維運文件](docs/azure.md) 與 [CI/CD](docs/ci-cd.md)。
