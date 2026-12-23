# Agent Rules

- Start from [the project checkpoint](docs/PROJECT_CONTEXT.md). Load only relevant runbooks, audit findings, implementation and test evidence. Establish the gap before proposing a change.
- Work on one development task at a time. Preserve unrelated edits and resume from the last verified checkpoint after interruptions.
- Start with `scripts/commerce.ps1 -Action Plan`. Reuse the release scripts and existing validation results before adding checks or build steps.
- Execute directly by default. Use subagents only when explicitly requested.
- Production activation and rollback require explicit human approval for the intended application and full commit. The authorized operator runs `scripts/commerce-production.sh` from a controlled console. Keep production credentials and console access out of autonomous development sessions.

- Keep changes scoped to the user request. Do not refactor, redesign, or touch unrelated files.
- Do not repeat completed audits, investigations or unrelated regression suites without a specific reason. Keep context, documentation, MCP calls and delegation proportional to the task.
- Split large features into focused stages with clear completion criteria and a review checkpoint for each stage.
- When delegating, give the agent a clear scope and ask for a handoff at the implementation checkpoint. Avoid repeated status polling and rereading files under active edit. Review the completed diff once at the checkpoint and revisit only corrections or a specific unresolved risk.
- Use PowerShell-compatible commands on Windows. Use explicit paths or PowerShell arrays in place of Bash brace expansion.
- Preserve working and manually accepted behaviour unless a change is requested or a defect is demonstrated.
- Reuse existing services, components, business rules, configuration, automation and test utilities before introducing alternatives.
- Do not add abstractions, files, endpoints, components, or packages unless the requested change genuinely requires them.
- Do not invent business rules, delivery promises, payment behaviour, certifications, or policies.
- Limit new dependencies. Add one only when it is necessary and clearly justified.
- Separate confirmed defects, potential risks, business decisions and optional improvements. Report what was preserved, what changed and what remains unverified.
- Do not investigate or fix unrelated issues.
- Target tests to the changed workflows. Expand coverage when shared dependencies, financial integrity, security or regression risk warrant it, or when explicitly requested.
- Reuse successful check results when the relevant code and execution conditions still apply. Run one focused validation pass for the affected applications, and rerun only checks affected by later changes or missing evidence.
- When release preparation is requested, use `commerce.ps1 -Action Prepare` once per affected application from the validated commit. Reuse verified artifacts and use the existing cutover command to coordinate operator preflight, backup, activation and health checks. Keep full-commit and digest verification and explicit human approvals.
- Record the exact build and test commands, observed durations when available, and results, including failures or incomplete runs. Include these in handoffs and final reports without estimating missing timings.
- Do not add or change tests unless explicitly requested or the change is high-risk, such as accounting, payments, migrations, authentication, security, or data integrity.
- Reserve independent QA by default for high-risk changes where a second review adds value. Retain focused payment, accounting, security, and data-integrity checks regardless of who implements the change.
- Broad QA is opt-in and should run only when explicitly requested.
- Treat a deployment request as an instruction to deploy using the existing setup, not as a request for a release audit. Do not introduce extra audit or validation phases unless explicitly requested.
- During deployment, stop on the first real deployment failure and report it. Do not continue to later deployment stages.
- Stop as soon as the requested work and targeted checks are complete, and keep the final response concise.
- Ask for approval before destructive, risky, credential, deployment, database, or production actions.
- Preserve existing QA and production safeguards when changing code or automation.

## FreshMooz design standard

Use the [FreshMooz design master](design-system/freshmooz/MASTER.md) for storefront and Admin UI work. Use the deployed production styling as the baseline and preserve existing behavior.

## Styling-only changes

For changes limited to fonts, spacing, alignment, colors, borders, or button appearance:

- Inspect only the affected component and its relevant CSS. Reuse existing styles and design tokens.
- Do not investigate authentication, APIs, or business logic.
- Do not probe browser availability or use browser automation unless requested.
- Run targeted lint only. Run TypeScript checks only if types or component interfaces change.
- Do not run production builds unless deploying.
- Do not invoke subagents.
- Stop once the requested changes and necessary checks are complete.

These limits do not replace the existing validation requirements for functional, payment, accounting, or security changes.
