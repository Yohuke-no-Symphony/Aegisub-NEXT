using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

internal sealed record TimelineSpeakerTurn(Guid Id, MediaTime Start, MediaTime End, bool NeedsReview, bool Editable = false);
