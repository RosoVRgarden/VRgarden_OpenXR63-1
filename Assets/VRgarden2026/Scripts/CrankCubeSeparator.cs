using UnityEngine;

/// <summary>
/// Moves two objects apart (and back together) according to a CrankWheel's value.
/// At value 0 they stay at their starting positions; at value 1 each one has moved
/// "Extra Distance" further out, along the line between them.
/// </summary>
public class CrankCubeSeparator : MonoBehaviour
{
    [SerializeField] CrankWheel m_Crank;
    [SerializeField] Transform m_LeftCube;
    [SerializeField] Transform m_RightCube;
    [Tooltip("How far each cube moves outwards at the end of the crank's range (metres).")]
    [SerializeField] float m_ExtraDistance = 0.5f;
    [Tooltip("Smoothing of the cube motion (higher = snappier).")]
    [SerializeField] float m_Smoothing = 10f;

    Vector3 m_LeftStart, m_RightStart, m_Outward;

    void Start()
    {
        m_LeftStart = m_LeftCube.position;
        m_RightStart = m_RightCube.position;
        m_Outward = (m_RightStart - m_LeftStart).normalized; // points from left to right
    }

    void Update()
    {
        if (m_Crank == null) return;
        float offset = m_Crank.value * m_ExtraDistance;
        float t = 1f - Mathf.Exp(-m_Smoothing * Time.deltaTime);
        m_LeftCube.position = Vector3.Lerp(m_LeftCube.position, m_LeftStart - m_Outward * offset, t);
        m_RightCube.position = Vector3.Lerp(m_RightCube.position, m_RightStart + m_Outward * offset, t);
    }
}
