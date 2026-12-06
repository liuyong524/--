namespace MES.Platform.Abstractions;

public enum ResultCode
{
    Ok = 0,
    UserDef100 = 100,
    UserDef150 = 150,
    InternalError = 200,
    Load_NotExist_UnitSN = 301,
    Load_RouteFail_WrongOP = 302,
    Load_Mismatch_PartTypeID = 303,
    Load_NotExist_PartTypeID = 304,
    Unit_Barcode_Empty = 400,
}