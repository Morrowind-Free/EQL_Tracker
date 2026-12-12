## Summary / 变更说明

- Describe what changed and why / 简述本次改动内容与原因。

## Checklist / 提交检查

- [ ] `dotnet test EQL_Tracker.sln -c Release` passes / 单元测试全部通过
- [ ] `EQL_Tracker.exe --smoke-test` passes / 无头 UI 冒烟测试通过
- [ ] Strictly read-only process access preserved (`PROCESS_VM_READ | PROCESS_QUERY_INFORMATION`) / 保持严格只读内存访问
- [ ] Bilingual UI strings (`zh-CN` & `en-US`) updated if UI changed / 如涉及界面文本，已同步更新中英双语词条
- [ ] Documentation screenshots regenerated if layout changed (`scripts/generate-screenshots.ps1`) / 如涉及界面布局改动，已重新生成文档截图
