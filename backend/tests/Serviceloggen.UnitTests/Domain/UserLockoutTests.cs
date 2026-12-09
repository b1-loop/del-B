using Serviceloggen.Domain.Entities;
using Serviceloggen.Domain.Enums;

namespace Serviceloggen.UnitTests.Domain;

// Testar regeln för låsning i User (MB-6): fem misslyckade inloggningar inom 15 minuter
// låser kontot i 15 minuter. Tiden skickas in till metoderna, så testerna kan "spola fram"
// klockan genom att räkna från en fast tidpunkt, utan att vänta på riktigt.
public class UserLockoutTests
{
    private static readonly DateTime Start = new(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc);

    private readonly User _user = new("1001", "Ida", UserRole.Staff, workplaceId: 1, passwordHash: "hash");

    [Fact]
    public void IsLocked_NewUser_IsFalse()
    {
        Assert.False(_user.IsLockedAt(Start));
    }

    [Fact]
    public void RegisterFailedLogin_FourTimes_DoesNotLock()
    {
        // Fyra fel räcker inte. Den som skriver fel några gånger ska inte bli utelåst.
        FailLogin(times: 4, from: Start);

        Assert.False(_user.IsLockedAt(Start.AddMinutes(4)));
    }

    [Fact]
    public void RegisterFailedLogin_FifthTimeWithin15Minutes_LocksAccount()
    {
        // MB-6: givet fem misslyckade inloggningar inom 15 minuter.
        // FailLogin gör ett försök i minuten, så det femte kommer fyra minuter efter det första.
        FailLogin(times: 5, from: Start);

        // Så: nästa försök möter ett låst konto.
        Assert.True(_user.IsLockedAt(Start.AddMinutes(5)));
    }

    [Fact]
    public void IsLocked_FifteenMinutesAfterLock_IsFalseAgain()
    {
        // Låsningen är tillfällig: den börjar vid det femte felet och går över efter 15 minuter.
        FailLogin(times: 5, from: Start);
        var lockedAt = Start.AddMinutes(4);

        Assert.True(_user.IsLockedAt(lockedAt.AddMinutes(14).AddSeconds(59)));
        Assert.False(_user.IsLockedAt(lockedAt.AddMinutes(15)));
    }

    [Fact]
    public void RegisterFailedLogin_FifthFailureAfterWindow_StartsOverAndDoesNotLock()
    {
        // Givet: fyra fel inom några minuter, och ett femte först 16 minuter efter det första.
        FailLogin(times: 4, from: Start);
        var later = Start.AddMinutes(16);

        _user.RegisterFailedLogin(later);

        // Så: fönstret har gått ut, räkningen började om och kontot är öppet.
        Assert.False(_user.IsLockedAt(later));
        Assert.Equal(1, _user.FailedLoginCount);
    }

    [Fact]
    public void RegisterSuccessfulLogin_AfterFourFailures_ResetsCounter()
    {
        // Givet: fyra fel, en lyckad inloggning och sedan fyra fel till, allt inom 15 minuter.
        FailLogin(times: 4, from: Start);
        _user.RegisterSuccessfulLogin();
        FailLogin(times: 4, from: Start.AddMinutes(5));

        // Så: felen läggs inte ihop till åtta. Kontot är öppet.
        Assert.False(_user.IsLockedAt(Start.AddMinutes(9)));
    }

    [Fact]
    public void RegisterFailedLogin_WhileLocked_DoesNotExtendLock()
    {
        // Givet: ett låst konto, och någon som fortsätter gissa under hela låsningen.
        FailLogin(times: 5, from: Start);
        var lockedAt = Start.AddMinutes(4);
        FailLogin(times: 10, from: lockedAt.AddMinutes(1));

        // Så: låsningen slutar ändå 15 minuter efter att den började.
        Assert.False(_user.IsLockedAt(lockedAt.AddMinutes(15)));
    }

    [Fact]
    public void RegisterFailedLogin_AfterLockExpired_NeedsFiveNewFailuresToLockAgain()
    {
        // Givet: kontot har varit låst och låsningen har gått ut.
        FailLogin(times: 5, from: Start);
        var afterLock = Start.AddMinutes(4).AddMinutes(15);

        // När: fyra nya fel. Så: inte låst. När: ett femte. Så: låst igen.
        FailLogin(times: 4, from: afterLock);
        Assert.False(_user.IsLockedAt(afterLock.AddMinutes(4)));

        _user.RegisterFailedLogin(afterLock.AddMinutes(4));
        Assert.True(_user.IsLockedAt(afterLock.AddMinutes(5)));
    }

    [Fact]
    public void RegisterFailedLogin_LocalTime_Throws()
    {
        // Lokal tid är ett programfel. Entiteten vägrar, så att den aldrig sparas av misstag.
        var localTime = new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() => _user.RegisterFailedLogin(localTime));
        Assert.Throws<ArgumentException>(() => _user.IsLockedAt(localTime));
    }

    // Hjälpmetod: gör ett antal misslyckade försök med en minuts mellanrum, med början vid "from".
    private void FailLogin(int times, DateTime from)
    {
        for (var i = 0; i < times; i++)
        {
            _user.RegisterFailedLogin(from.AddMinutes(i));
        }
    }
}