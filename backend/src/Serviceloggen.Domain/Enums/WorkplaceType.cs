namespace Serviceloggen.Domain.Enums;

// Vilken sorts arbetsplats det är.
// Kunden skiljer på fartyg och terminal: besättningen ser sitt fartyg
// och hamnpersonalen sin terminal (KF-3). Bara fartyg har avgångar.
public enum WorkplaceType
{
    // Ett fartyg, t.ex. M/S Nordvåg.
    Ship,

    // En terminal i hamn, t.ex. Terminal Göteborg.
    Terminal
}
