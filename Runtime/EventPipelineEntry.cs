namespace Sanne.EventBus
{

    public readonly struct EventPipelineEntry
    {
        public readonly string       EventTypeName;
        public readonly string       MetadataTypeName;
        public readonly string       FacadeName;
        public readonly int          Phase;
        public readonly TickSite     Tick;
        public readonly EventStorage Storage;
        public readonly string       SourceFile;
        public readonly int          SourceLine;

        public EventPipelineEntry(string eventTypeName, string metadataTypeName, string facadeName,
                                  int phase, TickSite tick, EventStorage storage,
                                  string sourceFile, int sourceLine)
        {
            EventTypeName    = eventTypeName;
            MetadataTypeName = metadataTypeName;
            FacadeName       = facadeName;
            Phase         = phase;
            Tick          = tick;
            Storage       = storage;
            SourceFile    = sourceFile;
            SourceLine    = sourceLine;
        }
    }
}
