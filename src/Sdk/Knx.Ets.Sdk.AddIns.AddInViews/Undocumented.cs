// Members that the documentation of 6.3 does not list, but apps for 6.0 call.

namespace Knx.Ets.Sdk.AddIns.AddInViews;

public partial interface IHostNotification
{
    void SetStatusbarText(string text1, string text2);
}
