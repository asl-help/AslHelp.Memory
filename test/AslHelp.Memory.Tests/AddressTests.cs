using NUnit.Framework;
using System;

namespace AslHelp.Memory.Tests;

[TestFixture]
public class AddressTests
{
    // Uses IntPtr.Size, because nuint.MaxValue doesn't exist on .NET Framework.
    private static readonly ulong _hostMaxValue = IntPtr.Size == 8 ? ulong.MaxValue : uint.MaxValue;

    // Adding an offset moves the address forward by that many bytes.
    [Test]
    public void Add_APositiveOffset_MovesForward()
    {
        Address address = new(0x1000);

        Assert.That(address + 0x10, Is.EqualTo(new Address(0x1010)));
    }

    // Adding a negative offset moves the address back.
    [Test]
    public void Add_ANegativeOffset_MovesBack()
    {
        Address address = new(0x1000);

        Assert.That(address + -0x10, Is.EqualTo(new Address(0xFF0)));
    }

    // Subtracting an offset moves the address back by that many bytes.
    [Test]
    public void Subtract_AnOffset_MovesBack()
    {
        Address address = new(0x1000);

        Assert.That(address - 0x20, Is.EqualTo(new Address(0xFE0)));
    }

    // Addresses compare by their value.
    [Test]
    public void CompareTo_TwoAddresses_OrdersByValue()
    {
        Address low = new(0x10);
        Address high = new(0x20);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(low, Is.LessThan(high));
            Assert.That(high, Is.GreaterThanOrEqualTo(low));
            Assert.That(low.CompareTo(high), Is.Negative);
        }
    }

    // ToString formats the value as uppercase hex with a 0x prefix.
    [Test]
    public void ToString_AnyAddress_FormatsAsUppercaseHex()
    {
        Address address = new(0xDEADBEEF);

        Assert.That(address.ToString(), Is.EqualTo("0xDEADBEEF"));
    }

    // Zero is the address with the value 0.
    [Test]
    public void Zero_Always_HasTheValueZero()
    {
        Assert.That(Address.Zero.Value, Is.Zero);
    }

    // An address converts to and from a nint.
    [Test]
    public void ExplicitConversion_ANint_RoundTrips()
    {
        nint value = 0x1234;
        var address = (Address)value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(address, Is.EqualTo(new Address(0x1234)));
            Assert.That((nint)address, Is.EqualTo(value));
        }
    }

    // A negative nint keeps its bits as an address of the host's pointer size, so -1 on a 32-bit host is 0xFFFFFFFF.
    [Test]
    public void ExplicitConversion_ANegativeNint_KeepsItsBitsWithoutSignExtension()
    {
        nint value = -1;

        Assert.That(((Address)value).Value, Is.EqualTo(_hostMaxValue));
    }

    // An address the host pointer can store converts even when the nint is negative.
    [Test]
    public void ExplicitConversion_AnAddressInTheUpperHalf_BecomesANegativeNint()
    {
        Address address = new(_hostMaxValue);

        Assert.That((nint)address, Is.EqualTo((nint)(-1)));
    }

    // The ends of the nint range keep their bits both ways, so the sign bit doesn't get lost or spread.
    [Test]
    public void ExplicitConversion_TheEndsOfTheNintRange_RoundTrip()
    {
        nint min = IntPtr.Size == 8 ? unchecked((nint)long.MinValue) : int.MinValue;
        nint max = IntPtr.Size == 8 ? unchecked((nint)long.MaxValue) : int.MaxValue;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((Address)min).Value, Is.EqualTo((_hostMaxValue >> 1) + 1));
            Assert.That((nint)(Address)min, Is.EqualTo(min));
            Assert.That(((Address)max).Value, Is.EqualTo(_hostMaxValue >> 1));
            Assert.That((nint)(Address)max, Is.EqualTo(max));
        }
    }

    // An address past the 32-bit range doesn't fit the pointer of a 32-bit host.
    [Test]
    public void ExplicitConversion_AnAddressWiderThanThePointer_Throws()
    {
        Assume.That(IntPtr.Size, Is.EqualTo(4));

        Address address = new(0x1_0000_0000);

        Assert.That(() => (nint)address, Throws.TypeOf<OverflowException>());
    }

    // An address that fits the host's pointer converts with its bits.
    [Test]
    public void TryToHostPointer_AnAddressThatFits_ReturnsItsBits()
    {
        Address address = new(_hostMaxValue);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(address.TryToHostPointer(out nint pointer), Is.True);
            Assert.That(pointer, Is.EqualTo((nint)(-1)));
        }
    }

    // An address past the 32-bit range doesn't fit the pointer of a 32-bit host and gives zero.
    [Test]
    public void TryToHostPointer_AnAddressWiderThanThePointer_ReturnsFalse()
    {
        Assume.That(IntPtr.Size, Is.EqualTo(4));

        Address address = new(0x1_0000_0000);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(address.TryToHostPointer(out nint pointer), Is.False);
            Assert.That(pointer, Is.EqualTo(IntPtr.Zero));
        }
    }

    // The distance between two addresses is a signed number of bytes.
    [Test]
    public void Subtract_AnotherAddress_GivesTheDistance()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new Address(0x1010) - new Address(0x1000), Is.EqualTo(0x10));
            Assert.That(new Address(0x1000) - new Address(0x1010), Is.EqualTo(-0x10));
        }
    }

    // A numeric format applies to the value without the 0x prefix.
    [Test]
    public void ToString_AFormat_FormatsTheValue()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new Address(0xABCD).ToString("X8", null), Is.EqualTo("0000ABCD"));
            Assert.That($"{new Address(0xABCD)}", Is.EqualTo("0xABCD"));
        }
    }
}
