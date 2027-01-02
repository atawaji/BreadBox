namespace Bread.Aim.Config;

public class FileLocationState : BaseSettings
{
    public string Gun1Config
    {
        get;
        set => SetField(ref field, value);
    } = "";

    public string Gun2Config
    {
        get;
        set => SetField(ref field, value);
    } = "";
}
