# Bread.WinUI3 (placeholder)

This folder is reserved for an optional WinUI 3 front end (`Themes`, `ViewModels`, `Views`).
It is not part of `Bread.sln` and no project exists yet.

The shipped desktop client is `src/Bread.Desktop`. A future WinUI 3 client should
reuse `Bread.Application` (`BreadHost`, `LogHub`, diagnostics) and
keep the same MVVM command surface so the WPF view-model tests remain the behavioral
reference. See the repository `README.md` for the current architecture and known limitations.
