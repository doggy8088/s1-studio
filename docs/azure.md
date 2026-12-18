# Azure 正式站

[S1 Studio](https://s1-studio.miniasp.com/) 使用台灣北部的 Azure Functions Flex Consumption。單一 .NET 11 隔離處理序提供靜態前端、評測報告、模型代理和模擬器。Cloudflare Pages 保留為備援站。

## 日常部署

安裝 Bun、.NET 11 SDK、Azure CLI、Make 與 zip。使用有權限的 Azure 帳號，確認使用的租戶、訂用帳戶與應用程式符合部署目標。

```sh
az login
az account show --query '{tenant:tenantId,subscription:id,name:name}'
az functionapp show -g rg-s1-studio-twn -n func-s1-studio-twn --query '{region:location,host:defaultHostName}'
bun install --frozen-lockfile
make check
make azure-deploy
make azure-smoke AZURE_URL=https://s1-studio.miniasp.com
```

- `make azure-build` 先執行 `make cf-build` 產生共用的靜態匯出。接著將 `dotnet publish` 結果和 `out/` 封裝至 `build/s1-studio.zip`，不會部署到 Pages。
- `make azure-deploy` 使用目前的 Azure CLI 訂用帳戶，透過 OneDeploy 上傳 ZIP，然後測試 Azure 預設網址。可以用 `AZURE_SUBSCRIPTION`、`AZURE_RG`、`AZURE_APP` 與 `AZURE_URL` 覆寫目標。
- [站台驗證](../scripts/smoke-azure.ts) 會檢查版本、JS 快取、評測報告兩種路徑與 HTTP 狀態，並用 Pages 的模擬器比對三種題型的 JSON。驗證不需模型金鑰。
- 既有 [GitHub Actions](../.github/workflows/deploy-cloudflare-pages.yml) 只部署 Pages。更新正式站時要執行上述 Azure 部署流程。

## 執行環境

| 設定 | 正式站 |
| --- | --- |
| 資源群組與區域 | `rg-s1-studio-twn`、`taiwannorth` |
| Function App | `func-s1-studio-twn`，Linux、Functions v4、`dotnet-isolated` 11.0 |
| 執行個體 | 2,048 MB，最多 40 個，未配置常駐執行個體。閒置後第一次請求可能較慢 |
| 儲存體 | Standard LRS，禁止匿名 Blob 存取。部署套件和 Functions 主機使用系統指派受控識別，儲存體帳戶範圍授予 Storage Blob Data Owner |
| 應用程式設定 | `AzureWebJobsStorage__accountName` 指向專用儲存體，`AzureWebJobsDisableHomepage=true` 讓根路徑交由應用程式處理 |
| 網路 | HTTPS Only、HTTP/2、停用 FTP、TLS 最低版本 1.2 |
| 憑證 | Azure App Service Managed Certificate，使用站台範圍的 SNI 繫結 |
| 記錄 | 未啟用 Application Insights。可從 Azure 入口網站檢視資源計量和活動記錄 |

[入口路由](../azure/S1Studio/Studio.cs) 將 GET 與 HEAD 對應到 [靜態檔案索引](../azure/S1Studio/StaticSite.cs)。只有發行套件中 `site/` 的檔案可公開讀取。Next.js 雜湊檔案使用長效快取，其他檔案透過 ETag 重新驗證。瀏覽器原有的 [設定和歷史紀錄](storage-and-profiles.md) 依附原網域，測試 Azure 預設網址會使用獨立的瀏覽器儲存空間。

## 自訂端點

[代理](../azure/S1Studio/Proxy.cs) 允許 Gemini、TypeSafe、Ollama Cloud、Cloudflare API 與符合 Foundry 網域和路徑的 HTTPS 端點。關閉自動重新導向與 Cookie 共用。金鑰由瀏覽器逐次傳給代理，部署時不需要設定任何供應商金鑰。

自訂服務若支援瀏覽器跨來源請求，可直接使用 Direct Mode。本機 Ollama 也使用這個模式。若需透過 Azure 代理，維護者可在 Function App 設定 `S1_PROXY_HOSTS`，以逗號分隔可信任的公開主機名稱，例如 `model.example.com,decision.example.org`。只接受 HTTPS 預設連接埠，請勿列入內網服務或不受信任的網域。

## DNS 與回復

`s1-studio.miniasp.com` 的 CNAME 直接指向 `func-s1-studio-twn.azurewebsites.net`，使用 DNS Only。保留 `asuid.s1-studio.miniasp.com` 的 Azure 驗證 TXT。維持直接指向 Azure 的 CNAME，讓 [Azure 受控憑證](https://learn.microsoft.com/azure/app-service/configure-ssl-certificate) 可以續期。管理憑證時請參考 [Flex Consumption 的站台憑證](https://learn.microsoft.com/azure/azure-functions/flex-consumption-how-to#configure-site-scoped-certificates)。

若發行後發生問題，優先重新部署上一版已驗證的 ZIP。若 Azure 無法服務，先確認 [Pages 備援站](https://s1-studio.pages.dev/) 可用，並在 Pages 確認原自訂網域及憑證可用。以 `cf` 查詢目前唯一的 CNAME，記錄 ID 和原值。下列指令使用 jq，預覽確認後移除最後一行的 `--dry-run` 即可回復先前設定。

```sh
host=s1-studio.miniasp.com
record=$(cf dns records list -z miniasp.com --name "$host" --type CNAME)
id=$(printf '%s' "$record" | jq -er 'select(length == 1 and .[0].content == "func-s1-studio-twn.azurewebsites.net" and .[0].proxied == false) | .[0].id')
cf dns records edit "${id:?}" -z miniasp.com --body '{"content":"s1-studio.pages.dev","proxied":true,"ttl":1}' --dry-run
```

變更後重新查詢 DNS、驗證 HTTPS 和模擬器。若要移除 Azure 資源，請先確定 DNS 已經移離該應用程式，避免留下無人使用的 CNAME。
