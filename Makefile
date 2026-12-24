# make save-push-all COMMIT_MSG="chore: sync changes"

SHELL := /bin/bash

# Optional override when running from outside the repo.
WORKDIR ?= $(abspath $(CURDIR)/..)

REPO_NAME := apinet
APINET_REPO := https://github.com/n3wang/apinet.git

CURRENT_DIR_NAME := $(notdir $(CURDIR))
ifeq ($(CURRENT_DIR_NAME),$(REPO_NAME))
APINET_DIR := $(CURDIR)
else
APINET_DIR := $(WORKDIR)/$(REPO_NAME)
endif

DEPLOY_DIR := /root/docker/sites/apinet

# IRL Quest content packs: a clone of their own repo, served by apinet from
# Content:Root (mounted into the container). Not in REPOS, so save-push-all
# never commits on the server.
CONTENT_REPO ?= git@github.com:n3wang/irl_quest_content.git
CONTENT_DIR ?= $(abspath $(APINET_DIR)/..)/irl_quest_content
HEALTH_URL ?= https://apinet.l.l0l.in/health

COMMIT_MSG ?= chore: sync changes

PROJECT := $(APINET_DIR)/TodoApi.csproj

# Migration settings.
# CONNECTION_STRING: override the target DB. When empty, the app's own config
#   wins (user-secrets in Development, appsettings/env elsewhere).
# MIGRATE_FAIL_FAST: 'true' aborts on a failed migration, 'false' warns and
#   continues. pull-all passes false so a pull never dies on an unreachable DB.
CONNECTION_STRING ?=
MIGRATE_ENV ?= Development
MIGRATE_FAIL_FAST ?= true

REPOS := $(APINET_DIR)

.PHONY: help clone-all pull-all save-push-all sync-all show-layout deploy-main mek migrate

help:
	@echo "Targets:"
	@echo "  make clone-all      # Clone repo in expected structure (if missing)"
	@echo "  make pull-all       # Pull latest changes, then apply migrations"
	@echo "  make migrate        # Apply pending EF migrations (idempotent)"
	@echo "  make save-push-all  # Add, commit, and push changes"
	@echo "  make mek            # Show git diff against master"
	@echo "  make sync-all       # pull-all + save-push-all"
	@echo "  make deploy-main    # pull apinet + content packs, rebuild, restart"
	@echo "  make show-layout    # Print resolved directory layout"
	@echo ""
	@echo "Optional vars:"
	@echo "  WORKDIR=/path       # Parent dir where repo should live (if not already in it)"
	@echo "  COMMIT_MSG='msg'    # Commit message for save-push-all"
	@echo "  CONNECTION_STRING=  # Target DB for migrate (default: app config)"
	@echo "  MIGRATE_ENV=        # ASPNETCORE_ENVIRONMENT for migrate (default: Development)"
	@echo ""

show-layout:
	@echo "APINET_DIR:  $(APINET_DIR)"
	@echo "DEPLOY_DIR:  $(DEPLOY_DIR)"
	@echo "CONTENT_DIR: $(CONTENT_DIR)"

clone-all:
	@set -e; \
	echo "==> Ensuring apinet repo"; \
	if [ ! -d "$(APINET_DIR)/.git" ]; then \
		mkdir -p "$(dir $(APINET_DIR))"; \
		git clone "$(APINET_REPO)" "$(APINET_DIR)"; \
	else \
		echo "    Repo exists: $(APINET_DIR)"; \
	fi; \
	echo "==> Ensuring content packs repo"; \
	if [ ! -d "$(CONTENT_DIR)/.git" ]; then \
		git clone "$(CONTENT_REPO)" "$(CONTENT_DIR)"; \
	else \
		echo "    Repo exists: $(CONTENT_DIR)"; \
	fi; \
	echo "Done."

pull-all:
	@set -e; \
	for repo in $(REPOS); do \
		echo "==> Pulling $$repo"; \
		if [ ! -d "$$repo/.git" ]; then \
			echo "    Skipping (not a git repo): $$repo"; \
			continue; \
		fi; \
		git -C "$$repo" pull --rebase --autostash || git -C "$$repo" pull --rebase; \
	done
	@"$(MAKE)" --no-print-directory migrate MIGRATE_FAIL_FAST=false
	@echo "Done."

# Idempotent: applies only pending migrations, no-ops when the DB is current.
# Skips cleanly (exit 0) when the .NET SDK or dotnet-ef is absent -- on the
# deploy host the app applies migrations itself at startup (see Program.cs).
migrate:
	@set -e; \
	echo "==> Applying database migrations"; \
	if [ ! -f "$(PROJECT)" ]; then \
		echo "    Skipping (project not found): $(PROJECT)"; \
		exit 0; \
	fi; \
	if ! command -v dotnet >/dev/null 2>&1; then \
		echo "    Skipping (no .NET SDK on this host)"; \
		echo "    The app applies migrations on startup instead."; \
		exit 0; \
	fi; \
	if ! dotnet ef --version >/dev/null 2>&1; then \
		echo "    Skipping (dotnet-ef not installed). Install with:"; \
		echo "      dotnet tool install --global dotnet-ef"; \
		exit 0; \
	fi; \
	export ASPNETCORE_ENVIRONMENT="$(MIGRATE_ENV)"; \
	if [ -n "$(CONNECTION_STRING)" ]; then \
		export ConnectionStrings__DefaultConnection="$(CONNECTION_STRING)"; \
	fi; \
	if dotnet ef database update --project "$(PROJECT)"; then \
		echo "    Migrations up to date."; \
	elif [ "$(MIGRATE_FAIL_FAST)" = "false" ]; then \
		echo ""; \
		echo "WARN: migration failed (DB unreachable or migration error)."; \
		echo "      Re-run on its own with: make migrate"; \
	else \
		echo ""; \
		echo "ERROR: migration failed."; \
		exit 1; \
	fi

save-push-all:
	@set -e; \
	for repo in $(REPOS); do \
		echo "==> Processing $$repo"; \
		if [ ! -d "$$repo/.git" ]; then \
			echo "    Skipping (not a git repo): $$repo"; \
			continue; \
		fi; \
		git -C "$$repo" add -A; \
		if git -C "$$repo" diff --cached --quiet; then \
			echo "    No changes to commit"; \
		else \
			git -C "$$repo" commit -m "$(COMMIT_MSG)"; \
		fi; \
		branch=$$(git -C "$$repo" symbolic-ref --short -q HEAD || true); \
		if [ -z "$$branch" ]; then \
			echo "    Detached HEAD, skipping push"; \
			continue; \
		fi; \
		git -C "$$repo" push origin "$$branch"; \
	done; \
	echo "Done."

sync-all: pull-all save-push-all

mek:
	@set -e; \
	for repo in $(REPOS); do \
		echo "==> Diff vs master: $$repo"; \
		if [ ! -d "$$repo/.git" ]; then \
			echo "    Skipping (not a git repo): $$repo"; \
			continue; \
		fi; \
		if git -C "$$repo" show-ref --verify --quiet refs/heads/master; then \
			git -C "$$repo" --no-pager diff master...HEAD; \
		elif git -C "$$repo" show-ref --verify --quiet refs/remotes/origin/master; then \
			git -C "$$repo" --no-pager diff origin/master...HEAD; \
		else \
			echo "    Skipping (master branch not found in $$repo)"; \
		fi; \
		echo ""; \
	done

deploy-main:
	@set -e; \
	echo "==> Pulling apinet"; \
	if [ -d "$(APINET_DIR)/.git" ]; then \
		git -C "$(APINET_DIR)" pull --rebase --autostash || git -C "$(APINET_DIR)" pull --rebase; \
	else \
		echo "    Warning: apinet repo not found: $(APINET_DIR)"; \
	fi; \
	echo "==> Pulling content packs"; \
	if [ -d "$(CONTENT_DIR)/.git" ]; then \
		git -C "$(CONTENT_DIR)" pull --ff-only; \
	else \
		echo "    Warning: content repo not found: $(CONTENT_DIR) (run make clone-all)"; \
	fi; \
	echo "==> Building and restarting (docker compose up -d --build)"; \
	cd "$(DEPLOY_DIR)" && docker compose up -d --build; \
	echo "==> Waiting for apinet to become healthy..."; \
	APINET_OK=false; \
	for i in $$(seq 1 24); do \
		sleep 5; \
		STATUS=$$(docker inspect --format='{{.State.Status}}' apinet 2>/dev/null || echo "unknown"); \
		echo "    [$$i/24] apinet: $$STATUS"; \
		if [ "$$STATUS" = "running" ]; then APINET_OK=true; break; fi; \
		if [ "$$STATUS" = "restarting" ]; then \
			echo ""; \
			echo "ERROR: apinet is crash-looping. Last 60 log lines:"; \
			docker logs --tail=60 apinet; \
			exit 1; \
		fi; \
	done; \
	echo "==> Service status"; \
	cd "$(DEPLOY_DIR)" && docker compose ps; \
	echo ""; \
	if [ "$$APINET_OK" = "true" ]; then \
		echo "==> Deploy complete."; \
	else \
		echo "WARN: apinet did not reach 'running' within 2 min — check logs with: docker logs apinet"; \
	fi
