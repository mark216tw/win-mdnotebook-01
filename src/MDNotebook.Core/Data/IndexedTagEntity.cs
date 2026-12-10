namespace Com.MdNotebook.Core.Data;

public sealed class IndexedTagEntity
{
    public int Id { get; set; }
    public required string NoteRelativePath { get; set; }
    public required string Tag { get; set; }
}
