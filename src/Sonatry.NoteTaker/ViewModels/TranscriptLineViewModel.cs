namespace Sonatry.NoteTaker.ViewModels;

public sealed class TranscriptLineViewModel(TranscriptSegment initial) : ObservableObject
{
    private TranscriptSegment segment = initial;
    private string annotation = "";
    public string Annotation
    {
        get => annotation; set
        {
            if (Set(ref annotation, value))
                Raise(nameof(HasAnnotation));
        }
    }
    public bool HasAnnotation => !string.IsNullOrEmpty(Annotation);
    public Guid Id => segment.SegmentId;
    public string Time => segment.Start.ToString(@"hh\:mm\:ss");
    public string Text => segment.Text;
    public string Speaker => segment.SpeakerId ?? segment.TrackId;
    public string DisplaySpeaker => segment.SpeakerId ?? UiText.Track(segment.TrackId);
    public string Reference => $"{Time} · {Speaker} · r{segment.Revision}";
    public TranscriptSegment Segment => segment;
    public void Update(TranscriptSegment value)
    {
        if (segment == value)
            return;
        segment = value;
        Raise(nameof(Segment));
        Raise(nameof(Time));
        Raise(nameof(Text));
        Raise(nameof(Speaker));
        Raise(nameof(DisplaySpeaker));
        Raise(nameof(Reference));
    }
}
