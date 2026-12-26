# Changelog

All notable changes to `RetroCore.Commands.Abstractions` will be documented in
this file. Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added
- Initial attribute surface: `CommandModuleAttribute`, `CommandAttribute`,
  `ArgAttribute`, `OptAttribute`.
- Core interfaces: `ICommandModule`, `ICommandDescriptor`,
  `IParameterDescriptor`, `IOptionDescriptor`, `ICommandInvocation`,
  `ICommandResult`, `ICommandContext`, `ICommandDispatcher`,
  `ICommandOutputSink`, `ICommandPrompter`.
- Structured output model: `ITableModel`, `ITreeModel`, `ITreeNode`,
  `IProgressModel`.
- Named delegates: `ModuleActivationPredicate`, `CompletionProvider`,
  `ContextChanged`, `CommandOutputLine`, `MachineThreadAction`.
- Default value implementations: `CommandInvocation`, `CommandResult`,
  `CompletionItem`, `TableModel`, `TreeModel`, `ProgressModel`.
- Enums: `ParameterType`, `CommandInvocationSource`.
