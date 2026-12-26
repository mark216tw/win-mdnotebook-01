using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Helpers;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, string> _paletteShortcuts = [];

    private async Task ShowOrphanAttachmentsDialogAsync()
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var orphans = await _viewModel.FindOrphanAttachmentsAsync();
        if (orphans.Count == 0)
        {
            var emptyDialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_OrphanAttachmentsTitle", "孤立附件清理工具"),
                Content = $"在附件資料夾「{_viewModel.SettingsService.Current.AttachmentsFolder}」中沒有發現未被引用的孤立附件。",
                CloseButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
                XamlRoot = RootGrid.XamlRoot,
            };
            await emptyDialog.ShowAsync();
            return;
        }

        var checkBoxes = new List<(CheckBox Box, OrphanAttachmentItem Item)>();
        var listPanel = new StackPanel { Spacing = 6 };
        foreach (var item in orphans)
        {
            var cb = new CheckBox
            {
                IsChecked = true,
                Content = $"{item.RelativePath}  ({item.FormattedSize})",
            };
            checkBoxes.Add((cb, item));
            listPanel.Children.Add(cb);
        }

        var totalBytes = orphans.Sum(o => o.SizeBytes);
        var summaryText = new TextBlock
        {
            Text = $"共掃描到 {orphans.Count} 個未被引用的附件（總計 {totalBytes / 1024.0:0.0} KB），勾選後點擊刪除：",
            TextWrapping = TextWrapping.Wrap,
        };

        var selectAllBtn = new Button { Content = "全選", FontSize = 12, Padding = new Thickness(8, 2, 8, 2) };
        selectAllBtn.Click += (_, _) =>
        {
            foreach (var (box, _) in checkBoxes)
            {
                box.IsChecked = true;
            }
        };

        var deselectAllBtn = new Button { Content = "取消全選", FontSize = 12, Padding = new Thickness(8, 2, 8, 2) };
        deselectAllBtn.Click += (_, _) =>
        {
            foreach (var (box, _) in checkBoxes)
            {
                box.IsChecked = false;
            }
        };

        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actionRow.Children.Add(selectAllBtn);
        actionRow.Children.Add(deselectAllBtn);

        var scroll = new ScrollViewer { MaxHeight = 280, Content = listPanel };
        var container = new StackPanel { Spacing = 10, Width = 460 };
        container.Children.Add(summaryText);
        container.Children.Add(actionRow);
        container.Children.Add(scroll);

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_OrphanAttachmentsTitle", "孤立附件清理工具"),
            Content = container,
            PrimaryButtonText = "刪除所選附件",
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var selectedPaths = checkBoxes
                .Where(x => x.Box.IsChecked == true)
                .Select(x => x.Item.RelativePath)
                .ToList();

            if (selectedPaths.Count > 0)
            {
                var confirmDialog = new ContentDialog
                {
                    Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
                    Content = $"確定要刪除這 {selectedPaths.Count} 個未引用附件嗎？將移至資源回收筒（網路磁碟等不支援的位置會永久刪除）。",
                    PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
                    CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = RootGrid.XamlRoot,
                };

                if (await confirmDialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    _viewModel.DeleteOrphanAttachments(selectedPaths);
                }
            }
        }
    }

    private Task ShowQuickSwitcherAsync()
    {
        if (!_viewModel.HasOpenVault)
        {
            return Task.CompletedTask;
        }

        OpenPalette(notesMode: true);
        return Task.CompletedTask;
    }

    private Task ShowCommandPaletteAsync()
    {
        OpenPalette(notesMode: false);
        return Task.CompletedTask;
    }

    private void OpenPalette(bool notesMode)
    {
        _paletteIsNotesMode = notesMode;
        BuildPaletteCommands();

        PaletteSearchBox.Text = string.Empty;
        PaletteHintText.Text = notesMode
            ? "↑↓ 選擇 · Enter 開啟或建立 · # 跳轉標題 · :行號 · Esc 取消"
            : ResourceHelper.GetString("Palette_HintCommands", "↑↓ 選擇 · Enter 執行 · Esc 取消");
        BuildPaletteItems(string.Empty);
        PaletteOverlay.Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => PaletteSearchBox.Focus(FocusState.Programmatic));
    }

    private void ClosePalette()
    {
        PaletteOverlay.Visibility = Visibility.Collapsed;
        PaletteListView.ItemsSource = null;
        _paletteItems = [];
    }

    private void OnPaletteOverlayTapped(object sender, TappedRoutedEventArgs e)
    {
        ClosePalette();
    }

    private void OnPalettePanelTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnPaletteSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        BuildPaletteItems(PaletteSearchBox.Text);
    }

    private void OnPaletteSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                e.Handled = true;
                ClosePalette();
                break;
            case VirtualKey.Down:
                e.Handled = true;
                if (_paletteItems.Count > 0)
                {
                    PaletteListView.SelectedIndex = Math.Min(PaletteListView.SelectedIndex + 1, _paletteItems.Count - 1);
                    PaletteListView.ScrollIntoView(PaletteListView.SelectedItem);
                }

                break;
            case VirtualKey.Up:
                e.Handled = true;
                if (_paletteItems.Count > 0)
                {
                    PaletteListView.SelectedIndex = Math.Max(PaletteListView.SelectedIndex - 1, 0);
                    PaletteListView.ScrollIntoView(PaletteListView.SelectedItem);
                }

                break;
            case VirtualKey.Enter:
                e.Handled = true;
                _ = InvokePaletteSelectionAsync();
                break;
        }
    }

    private void OnPaletteItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PaletteItemViewModel item)
        {
            PaletteListView.SelectedItem = item;
            _ = InvokePaletteSelectionAsync();
        }
    }

    private void BuildPaletteItems(string query)
    {
        var trimmed = query.Trim();
        var items = new List<PaletteItemViewModel>();

        if (_paletteIsNotesMode && trimmed.StartsWith('#'))
        {
            var headingQuery = trimmed[1..].Trim();
            foreach (var heading in _viewModel.OutlineHeadings)
            {
                var score = FuzzyMatcher.Score(headingQuery, heading.Text);
                if (score >= 0)
                {
                    items.Add(new PaletteItemViewModel
                    {
                        Title = $"{new string('#', Math.Clamp(heading.Level, 1, 6))} {heading.Text}",
                        Subtitle = $"第 {heading.LineNumber} 行",
                        Glyph = "\uE8FD",
                        JumpLineNumber = heading.LineNumber,
                    });
                }
            }
        }
        else if (_paletteIsNotesMode && trimmed.StartsWith(':'))
        {
            if (int.TryParse(trimmed[1..].Trim(), out var targetLine) && targetLine > 0)
            {
                items.Add(new PaletteItemViewModel
                {
                    Title = $"跳轉至第 {targetLine} 行",
                    Subtitle = _viewModel.ActiveTab?.Title ?? string.Empty,
                    Glyph = "\uE751",
                    JumpLineNumber = targetLine,
                });
            }
        }
        else if (_paletteIsNotesMode)
        {
            var scored = new List<(NoteSummary Note, int Score)>();
            foreach (var note in _viewModel.AllNotes)
            {
                var best = Com.MdNotebook.Core.Helpers.FuzzyMatcher.Score(trimmed, note.NoteName);
                foreach (var alias in note.Aliases)
                {
                    best = Math.Max(best, Com.MdNotebook.Core.Helpers.FuzzyMatcher.Score(trimmed, alias));
                }

                if (best < 0)
                {
                    best = Com.MdNotebook.Core.Helpers.FuzzyMatcher.Score(trimmed, note.RelativePath);
                }

                if (best >= 0)
                {
                    scored.Add((note, best));
                }
            }

            var recentOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < _viewModel.RecentNotePaths.Count; index++)
            {
                recentOrder.TryAdd(_viewModel.RecentNotePaths[index], index);
            }

            var ranked = (trimmed.Length == 0
                    ? scored
                        .OrderBy(x => recentOrder.TryGetValue(x.Note.RelativePath, out var order) ? order : int.MaxValue)
                        .ThenBy(x => x.Note.NoteName, StringComparer.CurrentCultureIgnoreCase)
                    : scored
                        .OrderByDescending(x => x.Score)
                        .ThenBy(x => x.Note.NoteName, StringComparer.CurrentCultureIgnoreCase))
                .Take(100)
                .ToList();

            if (!string.IsNullOrWhiteSpace(trimmed) &&
                !ranked.Any(x => string.Equals(x.Note.NoteName, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                items.Add(new PaletteItemViewModel
                {
                    Title = ResourceHelper.Format("Palette_CreateItemFormat", trimmed),
                    Subtitle = ResourceHelper.GetString("Palette_CreateItemSubtitle", "按下 Enter 建立新筆記"),
                    Glyph = "\uE710",
                    CreateNoteName = trimmed,
                });
            }

            items.AddRange(ranked.Select(x => new PaletteItemViewModel
            {
                Title = x.Note.NoteName,
                Subtitle = x.Note.RelativePath,
                Glyph = "\uE8A5",
                Note = x.Note,
            }));
        }
        else
        {
            items.AddRange(_paletteCommands.Keys
                .Select(name => (Name: name, Score: Com.MdNotebook.Core.Helpers.FuzzyMatcher.Score(trimmed, name)))
                .Where(x => x.Score >= 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(x => new PaletteItemViewModel
                {
                    Title = x.Name,
                    Subtitle = _paletteShortcuts.TryGetValue(x.Name, out var shortcut)
                        ? $"{ResourceHelper.GetString("Palette_CommandSubtitle", "指令")} · {shortcut}"
                        : ResourceHelper.GetString("Palette_CommandSubtitle", "指令"),
                    Glyph = "\uE756",
                    CommandName = x.Name,
                }));
        }

        _paletteItems = items;
        PaletteListView.ItemsSource = items;
        PaletteListView.SelectedIndex = items.Count > 0 ? 0 : -1;
    }

    private void BuildPaletteCommands()
    {
        static string L(string key, string fallback) => ResourceHelper.GetString(key, fallback);

        _paletteCommands.Clear();
        _paletteShortcuts.Clear();
        _paletteShortcuts[L("Cmd_NewNote", "新增筆記")] = "Ctrl+N";
        _paletteShortcuts[L("Cmd_ReadingMode", "切換至閱讀模式")] = "Ctrl+E";
        _paletteShortcuts[L("Cmd_Back", "回到上一頁")] = "Alt+←";
        _paletteShortcuts[L("Cmd_Forward", "前往下一頁")] = "Alt+→";
        _paletteShortcuts[L("Cmd_ReopenClosedTab", "重新開啟關閉的頁籤")] = "Ctrl+Shift+T";
        _paletteShortcuts["切換專注模式 (收合左右側欄)"] = "Ctrl+Shift+Z";

        foreach (var (mode, name) in new[]
        {
            (DisplayModeOption.System, "跟隨系統"),
            (DisplayModeOption.Light, "淺色"),
            (DisplayModeOption.Dark, "深色"),
        })
        {
            _paletteCommands[$"顯示模式：{name}"] = () => ApplyAppearanceAsync(mode, _viewModel.SettingsService.Current.ThemePalette);
        }

        foreach (var (palette, name) in new[]
        {
            (ThemePaletteOption.WarmYellow, ResourceHelper.GetString("Theme_WarmYellow", "黃色護眼")),
            (ThemePaletteOption.ClassicBlue, ResourceHelper.GetString("Theme_ClassicBlue", "經典藍")),
            (ThemePaletteOption.ForestGreen, ResourceHelper.GetString("Theme_ForestGreen", "森林綠")),
            (ThemePaletteOption.TwilightPurple, ResourceHelper.GetString("Theme_TwilightPurple", "暮色紫")),
            (ThemePaletteOption.NeutralGray, ResourceHelper.GetString("Theme_NeutralGray", "中性灰")),
        })
        {
            _paletteCommands[$"配色主題：{name}"] = () => ApplyAppearanceAsync(_viewModel.SettingsService.Current.DisplayMode, palette);
        }

        _paletteCommands[L("Cmd_NewNote", "新增筆記")] = () => PromptCreateNoteAsync(GetDefaultNewNoteFolder());
        _paletteCommands[L("Cmd_DailyNote", "開啟或建立今日筆記")] = () => _viewModel.OpenDailyNoteAsync();
        _paletteCommands[L("Cmd_OpenGraph", "開啟全域關聯圖譜")] = () =>
        {
            _viewModel.OpenOrFocusGlobalGraphTab();
            return Task.CompletedTask;
        };
        _paletteCommands[L("Cmd_ApplyTemplate", "套用範本至目前筆記")] = ShowTemplatePickerAsync;
        _paletteCommands[L("Cmd_ManageTemplates", "管理範本")] = () =>
        {
            _viewModel.OpenOrFocusTemplatesTab();
            return Task.CompletedTask;
        };
        _paletteCommands[L("Cmd_LivePreview", "切換至即時預覽模式")] = () =>
        {
            EditorView.SetMode(EditorViewMode.LivePreview);
            _viewModel.SetActiveTabViewMode(EditorViewMode.LivePreview);
            return Task.CompletedTask;
        };
        _paletteCommands[L("Cmd_ReadingMode", "切換至閱讀模式")] = () =>
        {
            EditorView.SetMode(EditorViewMode.Reading);
            _viewModel.SetActiveTabViewMode(EditorViewMode.Reading);
            return Task.CompletedTask;
        };
        _paletteCommands[L("Cmd_SourceMode", "切換至原始碼模式")] = () =>
        {
            EditorView.SetMode(EditorViewMode.Source);
            _viewModel.SetActiveTabViewMode(EditorViewMode.Source);
            return Task.CompletedTask;
        };
        _paletteCommands[L("Cmd_OpenSettings", "開啟設定")] = () =>
        {
            _viewModel.OpenOrFocusSettingsTab();
            return Task.CompletedTask;
        };
        _paletteCommands[L("Cmd_ToggleSplit", "切換左右分割畫面")] = async () =>
        {
            if (_viewModel.IsSplitViewOpen)
            {
                _viewModel.CloseSplitView();
            }
            else if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
            {
                await _viewModel.OpenInSplitViewAsync(active.RelativePath);
            }
        };
        _paletteCommands[L("Cmd_ToggleBookmark", "加入或移除目前筆記書籤")] = async () =>
        {
            if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
            {
                await _viewModel.ToggleBookmarkAsync(active.RelativePath);
            }
        };
        _paletteCommands[L("Cmd_Back", "回到上一頁")] = () => _viewModel.NavigateBackAsync();
        _paletteCommands[L("Cmd_Forward", "前往下一頁")] = () => _viewModel.NavigateForwardAsync();
        _paletteCommands[L("Cmd_ReopenClosedTab", "重新開啟關閉的頁籤")] = async () =>
        {
            await _viewModel.ReopenLastClosedTabAsync();
        };
        _paletteCommands[L("Cmd_ExportPdf", "匯出目前筆記為 PDF")] = () => ExportTabToPdfAsync(EditorView, _viewModel.ActiveTab);
        _paletteCommands[L("Cmd_ExportHtml", "匯出目前筆記為獨立 HTML")] = () => ExportTabToHtmlAsync(EditorView, _viewModel.ActiveTab);
        _paletteCommands[L("Cmd_Print", "列印目前筆記")] = () => EditorView.PrintAsync();
        _paletteCommands[L("Cmd_Orphans", "清理孤立附件")] = ShowOrphanAttachmentsDialogAsync;
        _paletteCommands[L("Cmd_RefreshVault", "重新整理知識庫與索引")] = () => _viewModel.RefreshVaultAsync();
        _paletteCommands["切換專注模式 (收合左右側欄)"] = () =>
        {
            var anyOpen = _viewModel.IsLeftPaneOpen || _viewModel.IsRightPaneOpen;
            _viewModel.IsLeftPaneOpen = !anyOpen;
            _viewModel.IsRightPaneOpen = !anyOpen;
            return Task.CompletedTask;
        };
    }

    private async Task ApplyAppearanceAsync(DisplayModeOption mode, ThemePaletteOption palette)
    {
        _themeService.ApplyTheme(mode, palette);
        if (_viewModel.ActiveTab is { Kind: TabKind.Settings })
        {
            _settingsView?.Bind(_viewModel);
        }

        await _viewModel.SettingsService.SaveAsync();
    }

    private async Task InvokePaletteSelectionAsync()
    {
        if (PaletteListView.SelectedItem is not PaletteItemViewModel item)
        {
            return;
        }

        ClosePalette();

        if (item.JumpLineNumber is int jumpLine)
        {
            _viewModel.RequestScrollToLine(jumpLine);
        }
        else if (item.Note is not null)
        {
            await _viewModel.OpenNoteTabAsync(item.Note.RelativePath);
        }
        else if (!string.IsNullOrWhiteSpace(item.CreateNoteName))
        {
            await _viewModel.CreateNoteWithDefaultTemplateAsync(item.CreateNoteName);
        }
        else if (!string.IsNullOrWhiteSpace(item.CommandName) &&
                 _paletteCommands.TryGetValue(item.CommandName, out var action))
        {
            await action();
        }
    }

    private async Task ShowTemplatePickerAsync()
    {
        var title = ResourceHelper.GetString("Dialog_TemplateTitle", "套用範本");
        if (!_viewModel.HasOpenVault)
        {
            await ShowMessageDialogAsync(
                title,
                ResourceHelper.GetString("Dialog_TemplateNoVault", "請先開啟知識庫，才能插入範本。"));
            return;
        }

        if (_viewModel.ActiveTab is not { Kind: TabKind.Note })
        {
            await ShowMessageDialogAsync(
                title,
                ResourceHelper.GetString("Dialog_TemplateNoNote", "請先開啟一則筆記，才能插入範本。"));
            return;
        }

        try
        {
            var templates = _viewModel.TemplateService.GetTemplatePaths(_viewModel.SettingsService.Current);
            if (templates.Count == 0)
            {
                await ShowMessageDialogAsync(
                    title,
                    ResourceHelper.Format(
                        "Dialog_TemplateEmptyMessage",
                        _viewModel.SettingsService.Current.TemplatesFolder));
                return;
            }

            var list = new ListView
            {
                Height = 180,
                SelectionMode = ListViewSelectionMode.Single,
                ItemsSource = templates,
                SelectedIndex = 0,
            };

            var previewText = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                MaxHeight = 140,
            };
            var previewPanel = new ScrollViewer
            {
                Content = previewText,
                MaxHeight = 160,
                Padding = new Thickness(8),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollMode = ScrollMode.Disabled,
            };

            async Task UpdatePreviewAsync()
            {
                if (list.SelectedItem is not string selectedPath)
                {
                    previewText.Text = string.Empty;
                    return;
                }

                try
                {
                    previewText.Text = await _viewModel.TemplateService.ReadTemplateAsync(selectedPath);
                }
                catch (Exception ex)
                {
                    previewText.Text = ex.Message;
                }
            }

            list.SelectionChanged += async (_, _) => await UpdatePreviewAsync();
            await UpdatePreviewAsync();

            var modeOptions = new RadioButtons
            {
                SelectedIndex = 0,
                Items =
                {
                    ResourceHelper.GetString("Dialog_TemplateModeInsert", "插入至游標位置"),
                    ResourceHelper.GetString("Dialog_TemplateModeReplace", "取代整篇內容"),
                },
            };

            var container = new StackPanel
            {
                Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            container.Children.Add(list);
            container.Children.Add(modeOptions);
            container.Children.Add(previewPanel);

            var dialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_TemplatePickerTitle", "套用範本"),
                Content = container,
                PrimaryButtonText = ResourceHelper.GetString("Dialog_TemplateApply", "套用"),
                CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary || list.SelectedItem is not string chosenTemplate)
            {
                return;
            }

            var rendered = await _viewModel.RenderTemplateForActiveNoteAsync(chosenTemplate);
            if (rendered is null)
            {
                await ShowMessageDialogAsync(
                    title,
                    ResourceHelper.GetString("Dialog_TemplateNoNote", "請先開啟一則筆記，才能插入範本。"));
                return;
            }

            var replaceDocument = modeOptions.SelectedIndex == 1;
            var applied = replaceDocument
                ? EditorView.TryReplaceDocument(rendered.Content, rendered.CursorOffset)
                : EditorView.TryInsertText(rendered.Content, rendered.CursorOffset);
            if (!applied)
            {
                await ShowMessageDialogAsync(
                    title,
                    ResourceHelper.GetString("Dialog_TemplateEditorNotReady", "編輯器尚未載入完成，請稍後再試。"));
            }
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = ResourceHelper.Format("Dialog_TemplateFailed", ex.Message);
        }
    }

    private async Task<(string Name, string? TemplatePath, string? FolderPath)?> ShowCreateNoteDialogAsync(string? defaultFolderRelativePath)
    {
        var templates = _viewModel.TemplateService.GetTemplates(_viewModel.SettingsService.Current);
        var options = new List<TemplateOptionViewModel>
        {
            new(ResourceHelper.GetString("Dialog_NewNoteBlank", "空白筆記"), null),
        };
        options.AddRange(templates.Select(t => new TemplateOptionViewModel(t.Name, t.RelativePath)));

        var folders = _viewModel.VaultService.GetAllFolderRelativePaths();
        var folderOptions = new List<TemplateOptionViewModel>
        {
            new(ResourceHelper.GetString("Dialog_VaultRoot", "（知識庫根目錄）"), null),
        };
        folderOptions.AddRange(folders.Select(f => new TemplateOptionViewModel(f, f)));

        var input = new TextBox
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteDefaultName", "未命名筆記"),
            PlaceholderText = ResourceHelper.GetString("Dialog_NamePlaceholder", "請輸入名稱"),
        };
        input.SelectAll();

        var folderCombo = new ComboBox
        {
            ItemsSource = folderOptions,
            DisplayMemberPath = nameof(TemplateOptionViewModel.DisplayName),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var defaultFolderIndex = folderOptions.FindIndex(o =>
            !string.IsNullOrWhiteSpace(defaultFolderRelativePath) &&
            string.Equals(o.RelativePath, defaultFolderRelativePath, StringComparison.OrdinalIgnoreCase));
        folderCombo.SelectedIndex = defaultFolderIndex >= 0 ? defaultFolderIndex : 0;

        var templateCombo = new ComboBox
        {
            ItemsSource = options,
            DisplayMemberPath = nameof(TemplateOptionViewModel.DisplayName),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var defaultTemplate = _viewModel.SettingsService.Current.NewNoteTemplatePath;
        var defaultIndex = options.FindIndex(o =>
            !string.IsNullOrWhiteSpace(defaultTemplate) &&
            string.Equals(o.RelativePath, defaultTemplate, StringComparison.OrdinalIgnoreCase));
        templateCombo.SelectedIndex = defaultIndex >= 0 ? defaultIndex : 0;

        var container = new StackPanel { Spacing = 10, Width = 400 };
        container.Children.Add(new TextBlock
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteNameLabel", "筆記名稱"),
        });
        container.Children.Add(input);
        container.Children.Add(new TextBlock
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteFolderLabel", "儲存位置"),
        });
        container.Children.Add(folderCombo);
        container.Children.Add(new TextBlock
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteTemplateLabel", "套用範本"),
        });
        container.Children.Add(templateCombo);

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_NewNoteTitle", "新增筆記"),
            Content = container,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        var name = input.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var templatePath = (templateCombo.SelectedItem as TemplateOptionViewModel)?.RelativePath;
        var folderPath = (folderCombo.SelectedItem as TemplateOptionViewModel)?.RelativePath;
        return (name, templatePath, folderPath);
    }

    private async Task ShowMessageDialogAsync(string title, string content)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = content,
            CloseButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            XamlRoot = RootGrid.XamlRoot,
        };

        await dialog.ShowAsync();
    }
}
