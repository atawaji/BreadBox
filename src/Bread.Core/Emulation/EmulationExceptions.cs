namespace Bread.Core.Emulation;

using Bread.Core.Common;

/// <summary>
/// Base exception for emulation related failures.
/// </summary>
public class EmulationException : BreadException
{
    public EmulationException()
    {
    }

    public EmulationException(string message)
        : base(message)
    {
    }

    public EmulationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Raised when emulation can not start because one or more slots are invalidated.
/// </summary>
public class SlotInvalidatedException : EmulationException
{
    public SlotInvalidatedException()
    {
    }

    public SlotInvalidatedException(string message)
        : base(message)
    {
    }

    public SlotInvalidatedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Base exception for virtual gamepad failures.
/// </summary>
public class GamepadException : BreadException
{
    public GamepadException()
    {
    }

    public GamepadException(string message)
        : base(message)
    {
    }

    public GamepadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public class VirtualBusNotInstalledException : GamepadException
{
    public VirtualBusNotInstalledException(string message)
        : base(message)
    {
    }
}

public class VirtualBusFullException : GamepadException
{
    public VirtualBusFullException(string message)
        : base(message)
    {
    }
}

public class GamepadIsInUseException : GamepadException
{
    public GamepadIsInUseException(string message)
        : base(message)
    {
    }
}

public class GamepadOwnedException : GamepadException
{
    public GamepadOwnedException(string message)
        : base(message)
    {
    }
}

public class XboxAccessoriesNotInstalledException : GamepadException
{
    public XboxAccessoriesNotInstalledException(string message)
        : base(message)
    {
    }
}

public class XinputSlotsFullException : GamepadException
{
    public XinputSlotsFullException(string message)
        : base(message)
    {
    }
}
