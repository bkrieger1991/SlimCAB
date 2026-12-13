using System.Text;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.Changes;

public interface IIcsFeedGenerator
{
    string Generate(IReadOnlyList<ChangeListItemDto> changes, string calendarName = "SlimCAB Change Schedule");
}
