# Product glossary API enforces the glossary read permission

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/80

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open the products list
2. Open product BIRD toxicology 360 (fresh) (id 495)
3. Call the glossary endpoint directly
4. FAILED: FAILED: no Glossary tab but GET glossary returned 200

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-glossary-api-permission-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-glossary-api-permission-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-products.png](before/01-products.png)
![02-product-page.png](before/02-product-page.png)
![03-after-call.png](before/03-after-call.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the products list
2. Open product BIRD toxicology 360 (fresh) (id 495)
3. Open the Glossary tab
4. Call the glossary endpoint directly
5. Open product Toxicology Atom Records Dataset (id 494)
6. Open the Glossary tab
7. Call the glossary endpoint directly
8. Open product Connected Toxicology Records (id 493)
9. Open the Glossary tab
10. Call the glossary endpoint directly
11. Open product Toxicology Bond Records Dataset (id 492)
12. Open the Glossary tab
13. Call the glossary endpoint directly
14. Open product Toxicology Molecule Reference Catalog (id 491)
15. Open the Glossary tab
16. Call the glossary endpoint directly
17. Open product BIRD superhero 360 (fresh) (id 490)
18. Open the Glossary tab
19. Call the glossary endpoint directly
20. Open product Superhero Gender Reference Categories (id 489)
21. Open the Glossary tab
22. Call the glossary endpoint directly
23. Open product Superhero Power Assignment Records (id 488)
24. Open the Glossary tab
25. Call the glossary endpoint directly

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-glossary-api-permission-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-backend-glossary-api-permission-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-products.png](after/01-products.png)
![02-product-page.png](after/02-product-page.png)
![03-glossary-tab-495.png](after/03-glossary-tab-495.png)
![03-glossary-tab.png](after/03-glossary-tab.png)
![04-after-call.png](after/04-after-call.png)
![04-call-495-200.png](after/04-call-495-200.png)
![06-glossary-tab-494.png](after/06-glossary-tab-494.png)
![07-call-494-200.png](after/07-call-494-200.png)
![09-glossary-tab-493.png](after/09-glossary-tab-493.png)
![10-call-493-200.png](after/10-call-493-200.png)
![12-glossary-tab-492.png](after/12-glossary-tab-492.png)
![13-call-492-200.png](after/13-call-492-200.png)
![15-glossary-tab-491.png](after/15-glossary-tab-491.png)
![16-call-491-200.png](after/16-call-491-200.png)
![18-glossary-tab-490.png](after/18-glossary-tab-490.png)
![19-call-490-200.png](after/19-call-490-200.png)
![19-call-490-403.png](after/19-call-490-403.png)
![21-glossary-tab-489.png](after/21-glossary-tab-489.png)
![22-call-489-200.png](after/22-call-489-200.png)
![24-glossary-tab-488.png](after/24-glossary-tab-488.png)
![25-call-488-200.png](after/25-call-488-200.png)
![failure.png](after/failure.png)
