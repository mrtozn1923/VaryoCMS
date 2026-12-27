namespace VaryoCms.Application.Common;

// Verified when the account does not exist, so "unknown email" takes as long as "wrong password" and the
// response time does not reveal which addresses have an account. Hash of a discarded random value.
public static class DummyPasswordHash
{
    public const string Value = "$2a$12$KAW9h5by9KgpvPXRq2Q2O.fSzKqoK36vwYBzTv5bqrFxFsSrq4tiu";
}
