# 持續整合與部署

正式站 [s1-studio.miniasp.com](https://s1-studio.miniasp.com/) 由 Azure Functions 提供服務。每次發布都使用 [Azure 部署與回復流程](azure.md)。

## GitHub Actions

[驗證工作流程](../.github/workflows/ci.yml) 在推送至 `main`、對 `main` 發出 Pull Request 或手動觸發時執行。工作流程只有讀取原始碼的權限，不會變更雲端資源。

1. 使用 Bun 與 .NET 11 SDK，依照 `bun.lock` 安裝相依套件。
2. 依序執行 `make typecheck`、`make lint` 和 `make test`。若有設定 `GEMINI_API_KEY`，測試會呼叫 Gemini Decisions API。
3. 執行 `make azure-build`，先匯出靜態前端，再封裝 .NET 11 Functions 與靜態檔案。CI 結束後不保留 ZIP。

## 發布正式站

確認 Azure CLI 所選的訂用帳戶後，從要發布的提交執行下列指令。

```sh
bun install --frozen-lockfile
make check
make azure-deploy
make azure-smoke AZURE_URL=https://s1-studio.miniasp.com
```

`make azure-deploy` 會重新建置、上傳套件並測試 Azure 預設網址。最後一行會再使用自訂網域驗證 HTTPS、靜態前端、快取、互動報告和 API。若要加上真實模型的測試，請在正式站選取已設定金鑰的 Profile，使用 Proxy Mode 送出一筆測試請求。

## Cloudflare Pages 相容性

舊 Pages 專案已移除。共用的 `make cf-build` 與 [Pages Functions](../functions/api) 仍可供其他站台使用，CI 不再讀取 Cloudflare 部署憑證。若要自行發布 Pages，請先建立專案，使用 Wrangler 登入並指定 `make cf-deploy CF_PROJECT=自己的專案名稱`。
