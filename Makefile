.PHONY: help install dev build cf-build cf-deploy azure-build azure-deploy azure-smoke start lint typecheck test check bump-patch clean

PORT ?= 3000
CF_PROJECT ?= s1-studio
AZURE_SUBSCRIPTION ?= $(shell az account show --query id -o tsv)
AZURE_RG ?= rg-s1-studio-twn
AZURE_APP ?= func-s1-studio-twn
AZURE_URL ?= https://$(AZURE_APP).azurewebsites.net

help: ## Show available make targets
	@echo "S1 Studio (s1-studio) — Common Tasks"
	@echo ""
	@awk 'BEGIN {FS = ":.*##"; printf "Usage:\n  make \033[36m<target>\033[0m\n\nTargets:\n"} /^[a-zA-Z0-9_-]+:.*?##/ { printf "  \033[36m%-14s\033[0m %s\n", $$1, $$2 }' $(MAKEFILE_LIST)

install: ## Install dependencies with bun
	bun install

dev: ## Start Next.js development server (default PORT=3000)
	bun run dev -- --port $(PORT)

build: ## Create standard Next.js production build
	bun run build

cf-build: ## Build static export (out/) + Cloudflare Pages Functions (functions/)
	bun run build:cf

cf-deploy: cf-build ## Deploy out/ and functions/ to Cloudflare Pages via Wrangler
	npx wrangler pages deploy out --project-name=$(CF_PROJECT)

azure-build: cf-build ## Package the static export and .NET 11 Functions app
	bash scripts/package-azure.sh

azure-deploy: azure-build ## Publish to Azure Functions and verify the deployed site
	az functionapp deployment source config-zip --subscription "$(AZURE_SUBSCRIPTION)" --resource-group "$(AZURE_RG)" --name "$(AZURE_APP)" --src build/s1-studio.zip --build-remote false --timeout 300 --output none
	$(MAKE) azure-smoke

azure-smoke: ## Check deployed assets and API compatibility without provider keys
	bun scripts/smoke-azure.ts "$(AZURE_URL)"

start: ## Start Next.js production server (default PORT=3000)
	bun run start -- --port $(PORT)

lint: ## Run ESLint code quality checks
	bun run lint

typecheck: ## Run TypeScript compiler type check (noEmit) for app and tests
	bun x tsc --noEmit
	bun x tsc --noEmit -p tests/tsconfig.json

test: ## Run unit + regression tests (live Gemini tests run only when GEMINI_API_KEY is set)
	bun test

check: typecheck lint test build ## Run full verification pipeline (typecheck + lint + test + build)

bump-patch: ## Bump package.json patch version (required on every AI agent code edit)
	node -e 'const fs=require("fs");const p=JSON.parse(fs.readFileSync("package.json","utf8"));const v=p.version.split(".").map(Number);v[2]=(v[2]||0)+1;p.version=v.join(".");fs.writeFileSync("package.json",JSON.stringify(p,null,2)+"\n");console.log("Bumped version to",p.version);'

clean: ## Remove Next.js build artifacts and caches
	rm -rf .next out tsconfig.tsbuildinfo .cf-api-backup
