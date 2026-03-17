using UnityEngine;
using FS1.Cms;

namespace FS1.Test.Cms
{
public class CmsTest : MonoBehaviour
{
    void Start()
    {
        Debug.Log("CmsTest 시작");
        
        CmsManager.Initialize();
        
        var accountType = EAccountType.Player;
        Debug.Log($"AccountType: {accountType}, IsValid: {accountType.IsValid()}");
        
        var itemId = new ItemNo(1001);
        Debug.Log($"ItemNo: {itemId.Value}");
        
        Debug.Log("CmsTest 완료");
    }
}
}