namespace Com.MdNotebook.Core.Models;

/// <summary>範本渲染結果；<see cref="CursorOffset"/> 為 <c>{{cursor}}</c> 標記在內容中的位置。</summary>
public sealed record TemplateRenderResult(string Content, int? CursorOffset);
