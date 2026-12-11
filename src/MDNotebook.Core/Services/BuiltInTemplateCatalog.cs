namespace Com.MdNotebook.Core.Services;

using Com.MdNotebook.Core.Models;

/// <summary>內建範本目錄，提供使用者可自行加入範本資料夾的預設內容。</summary>
public static class BuiltInTemplateCatalog
{
    public static IReadOnlyList<BuiltInTemplate> All { get; } =
    [
        new(
            "meeting",
            "會議紀錄",
            "議程、討論重點、決議與待辦事項",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [meeting]
            ---

            # {{title}}

            - 日期：{{date}}
            - 時間：{{time}}
            - 與會者：

            ## 議程

            {{cursor}}

            ## 討論重點

            ## 決議事項

            ## 待辦事項

            - [ ] 
            """),
        new(
            "daily",
            "每日筆記",
            "每日目標、筆記與待辦清單",
            """
            ---
            title: {{title}}
            created: {{date}}
            tags: [daily]
            ---

            # {{title}}

            ## 今日目標

            - [ ] 

            ## 筆記

            {{cursor}}

            ## 待辦事項

            - [ ] 
            """),
        new(
            "reading",
            "閱讀筆記",
            "摘要、重點摘錄與心得應用",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [reading]
            ---

            # {{title}}

            - 作者：
            - 來源：
            - 閱讀日期：{{date}}

            ## 摘要

            {{cursor}}

            ## 重點摘錄

            > 

            ## 心得與應用
            """),
        new(
            "project",
            "專案計畫",
            "專案概述、里程碑與風險因應",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [project]
            ---

            # {{title}}

            ## 專案概述

            {{cursor}}

            ## 目標

            ## 里程碑

            - [ ] 

            ## 風險與因應
            """),
        new(
            "weekly",
            "每週回顧",
            "本週成果、進行中事項與下週計畫",
            """
            ---
            title: {{title}}
            created: {{date}}
            tags: [review]
            ---

            # {{title}}

            ## 本週完成

            - [ ] 

            ## 進行中

            {{cursor}}

            ## 下週計畫

            - [ ] 

            ## 心得
            """),
        new(
            "general",
            "通用筆記",
            "含標題與建立時間的簡單筆記",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            ---

            # {{title}}

            {{cursor}}
            """),
        new(
            "study",
            "學習筆記",
            "課程主題、核心概念、範例整理與複習問題",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [study]
            ---

            # {{title}}

            - 主題／課程：
            - 日期：{{date}}
            - 參考資料：

            ## 核心概念

            {{cursor}}

            ## 範例與重點

            ## 疑問與複習題

            - [ ] 
            """),
        new(
            "bug",
            "問題排查",
            "問題現象、重現步驟、原因分析與解決方案",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [troubleshooting]
            ---

            # {{title}}

            - 發生時間：{{datetime}}
            - 環境／版本：

            ## 問題現象

            {{cursor}}

            ## 重現步驟

            1. 
            2. 

            ## 原因分析

            ## 解決方案

            ## 後續追蹤

            - [ ] 
            """),
        new(
            "decision",
            "決策紀錄",
            "背景問題、方案比較、最終決定與預期影響",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [decision]
            ---

            # {{title}}

            - 狀態：討論中
            - 日期：{{date}}

            ## 背景與問題

            {{cursor}}

            ## 候選方案

            ### 方案 A
            - 優點：
            - 缺點：

            ### 方案 B
            - 優點：
            - 缺點：

            ## 最終決定

            ## 預期影響與後續
            """),
        new(
            "interview",
            "訪談紀錄",
            "1-on-1 或訪談對象、核心問答與後續行動",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [interview]
            ---

            # {{title}}

            - 日期：{{date}}
            - 對象：
            - 主題：

            ## 重點問答

            {{cursor}}

            ## 關鍵觀察

            ## 後續行動

            - [ ] 
            """),
        new(
            "checklist",
            "任務清單",
            "目標說明、前置準備、執行步驟與驗收檢查",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [checklist]
            ---

            # {{title}}

            ## 目標

            {{cursor}}

            ## 前置準備

            - [ ] 

            ## 執行步驟

            - [ ] 
            - [ ] 

            ## 驗收檢查

            - [ ] 
            """),
        new(
            "idea",
            "靈感速記",
            "靈感來源、核心想法、延伸發想與下一步",
            """
            ---
            title: {{title}}
            created: {{datetime}}
            tags: [idea]
            ---

            # {{title}}

            - 來源：
            - 記錄時間：{{datetime}}

            ## 核心想法

            {{cursor}}

            ## 延伸發想

            - 

            ## 下一步

            - [ ] 
            """),
    ];
}
