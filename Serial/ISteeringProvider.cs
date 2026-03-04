/*
 * ISteeringProvider.cs - MEBC 2026
 * Kerndl Lukas
 *   using Serial;
 *   public class MeinKIScript : MonoBehaviour, ISteeringProvider
 *   {
 *       public float GetRudder() { return meineRuderVariable; }
 *       public float GetSpeed() { return meineSpeedVariable; }
 *   }
 */
namespace Serial
{

    public interface ISteeringProvider
    {
        
        float GetRudder(); // -1.0 bis +1.0
        float GetSpeed(); // -1.0 bis +1.0
    }
}














